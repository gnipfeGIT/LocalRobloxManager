using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalRobloxManager.Core;

public sealed partial class RobloxClient
{
    private static readonly Uri ShareEndpoint = new("https://apis.roblox.com/sharelinks/v1/resolve-link");
    private static readonly Uri UsernameEndpoint = new("https://users.roblox.com/v1/usernames/users");
    public async Task<RobloxProfile> ResolveUsernameAsync(string username, CancellationToken cancellation = default)
    {
        username = LaunchTarget.Username(username);
        using var request = new HttpRequestMessage(HttpMethod.Post, UsernameEndpoint);
        request.Content = JsonContent(new { usernames = new[] { username }, excludeBannedUsers = true });
        // Public lookup deliberately receives no account cookie, ticket or CSRF token.
        using var response = await _http.SendAsync(request, cancellation); CheckStatus(response);
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            var data = json.RootElement.GetProperty("data");
            if (data.GetArrayLength() == 0) throw new UserMessageException("That Roblox username was not found or is unavailable. Use the username, not the display name.");
            if (data.GetArrayLength() != 1) throw new JsonException();
            var item = data[0]; long id = item.GetProperty("id").GetInt64(); string name = item.GetProperty("name").GetString() ?? "";
            if (id <= 0 || !name.Equals(username, StringComparison.OrdinalIgnoreCase)) throw new JsonException();
            return new(id, name, name);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { throw new UserMessageException("Roblox returned an unfamiliar username lookup result. No launch was sent."); }
    }
    public async Task<LaunchTarget> ResolveTargetAsync(LaunchTarget target, string session, CancellationToken cancellation = default)
    {
        target.Validate();
        if (!target.IsPrivate) return target;
        if (target.ShareCode is { } share)
        {
            using var response = await ResolveShareAsync(share, session, cancellation);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound) throw new UserMessageException("The private-server share link is invalid or expired. Ask the owner for a fresh invite.");
            CheckStatus(response);
            try
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
                var invite = json.RootElement.GetProperty("privateServerInviteData");
                if (invite.ValueKind != JsonValueKind.Object) throw new JsonException();
                if (invite.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String &&
                    new[] { "Expired", "Invalid", "Unauthorized", "Revoked" }.Contains(status.GetString(), StringComparer.OrdinalIgnoreCase))
                    throw new UserMessageException("The private-server invite is expired, revoked or unavailable to this account.");
                var place = invite.GetProperty("placeId");
                long placeId = place.ValueKind == JsonValueKind.String ? long.Parse(place.GetString()!, CultureInfo.InvariantCulture) : place.GetInt64();
                string? code = invite.TryGetProperty("linkCode", out var link) ? link.ValueKind == JsonValueKind.String ? link.GetString() : link.GetRawText() : null;
                string? accessText = invite.TryGetProperty("accessCode", out var access) ? access.GetString() : null;
                Guid? accessCode = Guid.TryParseExact(accessText ?? code, "D", out var parsed) && parsed != Guid.Empty ? parsed : null;
                if (accessCode is not null && Guid.TryParseExact(code, "D", out _)) code = null;
                target = new(placeId, null) { PrivateLinkCode = code, AccessCode = accessCode };
                target.Validate();
                if (!target.IsPrivate) throw new JsonException();
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
            { throw new UserMessageException("Roblox could not resolve this private-server share link. Try the full /games/ invite link, or ask the owner for a new link."); }
        }
        if (target.AccessCode is not null) return target;
        if (target.PrivateLinkCode is not { } linkCode) throw new UserMessageException("The private-server invite has no usable link code. No public-game fallback was used.");
        Guid accessValue = await ReadPrivateAccessAsync(target.PlaceId, linkCode, session, cancellation);
        return target with { AccessCode = accessValue };
    }
    private async Task<HttpResponseMessage> ResolveShareAsync(string code, string session, CancellationToken cancellation)
    {
        string? csrf = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var request = Request(HttpMethod.Post, ShareEndpoint, session);
            request.Content = JsonContent(new { linkId = code, linkType = "Server" });
            request.Headers.Referrer = new("https://www.roblox.com/"); request.Headers.Add("Origin", "https://www.roblox.com");
            if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
            var response = await _http.SendAsync(request, cancellation);
            if (attempt == 0 && response.StatusCode == HttpStatusCode.Forbidden && response.Headers.TryGetValues("x-csrf-token", out var tokens))
            {
                csrf = tokens.FirstOrDefault(); response.Dispose();
                if (string.IsNullOrEmpty(csrf) || csrf.Length > 4096 || csrf.Any(char.IsControl)) throw new UserMessageException("Roblox rejected invite resolution. Refresh this account's sign-in.");
                continue;
            }
            return response;
        }
        throw new UserMessageException("Roblox rejected invite resolution. Refresh this account's sign-in.");
    }
    private async Task<Guid> ReadPrivateAccessAsync(long placeId, string code, string session, CancellationToken cancellation)
    {
        var uri = new Uri("https://www.roblox.com/games/" + placeId.ToString(CultureInfo.InvariantCulture) + "?privateServerLinkCode=" + Uri.EscapeDataString(code));
        for (int redirect = 0; redirect <= 3; redirect++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("Cookie", ".ROBLOSECURITY=" + SessionInput.Normalize(session));
            using var response = await _http.SendAsync(request, cancellation);
            if ((int)response.StatusCode is >= 300 and <= 399)
            {
                if (redirect == 3 || response.Headers.Location is not { } location || !Uri.TryCreate(uri, location, out var next) || !SameGamePage(next, placeId))
                    throw new UserMessageException("Roblox redirected private-server resolution outside this game's page. It was stopped; refresh sign-in or copy a fresh invite.");
                uri = next; continue;
            }
            CheckStatus(response);
            string html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellation));
            var matches = new List<Guid>();
            string uuid = @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})";
            foreach (string pattern in new[] { @"data-access-code\s*=\s*[""']" + uuid + @"[""']", @"""accessCode""\s*:\s*""" + uuid + @"""", @"Roblox\.GameLauncher\.joinPrivateGame\(\s*" + placeId.ToString(CultureInfo.InvariantCulture) + @"\s*,\s*[""']" + uuid + @"[""']" })
                foreach (Match match in Regex.Matches(html, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                    if (Guid.TryParseExact(match.Groups[1].Value, "D", out var found) && found != Guid.Empty) matches.Add(found);
            var distinct = matches.Distinct().ToArray();
            if (distinct.Length == 1) return distinct[0];
            throw new UserMessageException("Roblox did not provide an unambiguous private-server access code for this account. Check the invite, server permissions and Roblox sign-in. No public-game launch was sent.");
        }
        throw new UserMessageException("The private-server redirect limit was reached.");
    }
    private static bool SameGamePage(Uri uri, long placeId)
    {
        if (!LaunchTarget.Official(uri) || uri.Fragment.Length != 0) return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[0] == "games" && parts[1] == placeId.ToString(CultureInfo.InvariantCulture);
    }
    private static StringContent JsonContent(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
}
