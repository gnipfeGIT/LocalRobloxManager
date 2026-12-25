using System.Globalization;
using System.Text.RegularExpressions;

namespace LocalRobloxManager.Core;

public sealed record LaunchTarget(long PlaceId, Guid? JobId)
{
    public string? PrivateLinkCode { get; init; }
    public string? ShareCode { get; init; }
    public Guid? AccessCode { get; init; }
    public long? FollowUserId { get; init; }
    public bool IsPrivate => PrivateLinkCode is not null || ShareCode is not null || AccessCode is not null;
    public override string ToString() => FollowUserId is { } user ? $"Follow user {user}" : $"Place {PlaceId} ({(IsPrivate ? "private invite redacted" : JobId is null ? "public" : "specific server")})";
    public static bool ValidCode(string value) => value.Length is >= 6 and <= 256 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    public static string Username(string input)
    {
        string value = input.Trim(); if (value.StartsWith('@')) value = value[1..];
        if (!Regex.IsMatch(value, @"\A[A-Za-z0-9_]{3,20}\z", RegexOptions.CultureInvariant)) throw new UserMessageException("Enter a Roblox username (3–20 letters, digits or underscores), rather than a display name.");
        return value;
    }
    public static LaunchTarget Follow(long userId)
    { if (userId <= 0) throw new UserMessageException("The player ID is invalid."); return new(0, null) { FollowUserId = userId }; }
    public static LaunchTarget Parse(string place, string job)
    {
        string value = place.Trim(); string? link = null, share = null;
        if (value.Length > 2048 || value.Any(char.IsControl)) throw new UserMessageException("The game or private-server link is invalid.");
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            if (!Official(uri)) throw new UserMessageException("Use an HTTPS roblox.com game or private-server link.");
            var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2); string key = Uri.UnescapeDataString(pair[0]), text = pair.Length == 2 ? Uri.UnescapeDataString(pair[1]) : "";
                if (!query.TryAdd(key, text)) throw new UserMessageException("The link contains duplicate query parameters. Copy a fresh Roblox invite link.");
            }
            if (uri.AbsolutePath.TrimEnd('/') == "/share")
            {
                if (!query.TryGetValue("type", out string? type) || !type.Equals("Server", StringComparison.OrdinalIgnoreCase) || !query.TryGetValue("code", out share) || !ValidCode(share))
                    throw new UserMessageException("Use a private-server share link with code and type=Server.");
                value = "0";
            }
            else
            {
                var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || parts[0] != "games") throw new UserMessageException("Use a /games/PlaceID link or a private-server /share link.");
                value = parts[1];
                if (query.TryGetValue("privateServerLinkCode", out link) && !ValidCode(link)) throw new UserMessageException("The private-server invite code is invalid.");
                if (query.Keys.Any(k => k.Contains("private", StringComparison.OrdinalIgnoreCase) && !k.Equals("privateServerLinkCode", StringComparison.OrdinalIgnoreCase))) throw new UserMessageException("This private-server link format is unfamiliar. Copy the original invite from Roblox.");
                if (query.Keys.Any(k => k.Contains("accessCode", StringComparison.OrdinalIgnoreCase) || k.Equals("linkCode", StringComparison.OrdinalIgnoreCase))) throw new UserMessageException("Use the original Roblox private-server invite link.");
            }
        }
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long placeId) || placeId < (share is null ? 1 : 0)) throw new UserMessageException("Enter a positive Place ID, game link or private-server link.");
        Guid? jobId = null;
        if (!string.IsNullOrWhiteSpace(job))
        {
            if (link is not null || share is not null) throw new UserMessageException("Leave Server Job ID empty when using a private-server link.");
            if (!Guid.TryParseExact(job.Trim(), "D", out var parsed) || parsed == Guid.Empty) throw new UserMessageException("A server Job ID must be a non-empty UUID.");
            jobId = parsed;
        }
        var target = new LaunchTarget(placeId, jobId) { PrivateLinkCode = link, ShareCode = share }; target.Validate(); return target;
    }
    public static bool Official(Uri uri) => uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo.Length == 0 && (uri.Host == "www.roblox.com" || uri.Host == "roblox.com");
    public void Validate()
    {
        if (FollowUserId is { } user)
        { if (user <= 0 || PlaceId != 0 || JobId is not null || IsPrivate) throw new UserMessageException("The follow-player target is invalid."); return; }
        if (PlaceId < (ShareCode is null ? 1 : 0) || JobId == Guid.Empty || AccessCode == Guid.Empty ||
            PrivateLinkCode is { } link && !ValidCode(link) || ShareCode is { } share && !ValidCode(share) ||
            IsPrivate && JobId is not null || ShareCode is not null && (PrivateLinkCode is not null || AccessCode is not null))
            throw new UserMessageException("The launch destination is invalid.");
    }
    public string BuildPlayerUri(string ticket, long trackerId, DateTimeOffset now)
    {
        Validate();
        if (ShareCode is not null || IsPrivate && AccessCode is null) throw new UserMessageException("Resolve the private-server invite before launching.");
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 16384 || ticket.Any(c => c < 33 || c > 126)) throw new UserMessageException("Roblox returned an invalid launch ticket. Sign in again.");
        if (trackerId <= 0) throw new ArgumentOutOfRangeException(nameof(trackerId));
        string destination = "https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=";
        if (FollowUserId is { } user) destination += "RequestFollowUser&userId=" + user.ToString(CultureInfo.InvariantCulture);
        else
        {
            destination += (IsPrivate ? "RequestPrivateGame" : JobId is null ? "RequestGame" : "RequestGameJob") + "&placeId=" + PlaceId.ToString(CultureInfo.InvariantCulture);
            if (AccessCode is { } access) destination += "&accessCode=" + access.ToString("D") + (PrivateLinkCode is { } code ? "&linkCode=" + Uri.EscapeDataString(code) : "");
            if (JobId is { } job) destination += "&gameId=" + job.ToString("D");
            if (!IsPrivate) destination += "&isPlayTogetherGame=false";
        }
        destination += "&browserTrackerId=" + trackerId.ToString(CultureInfo.InvariantCulture);
        return "roblox-player:1+launchmode:play+gameinfo:" + Uri.EscapeDataString(ticket) + "+launchtime:" + now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) +
            "+placelauncherurl:" + Uri.EscapeDataString(destination) + "+browsertrackerid:" + trackerId.ToString(CultureInfo.InvariantCulture) + "+robloxLocale:en_us+gameLocale:en_us+channel:";
    }
}
