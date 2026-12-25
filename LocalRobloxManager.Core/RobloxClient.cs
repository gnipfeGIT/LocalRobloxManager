using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LocalRobloxManager.Core;

public sealed partial class RobloxClient : IDisposable
{
    private static readonly Uri ProfileEndpoint = new("https://users.roblox.com/v1/users/authenticated");
    private static readonly Uri TicketEndpoint = new("https://auth.roblox.com/v1/authentication-ticket/");
    private readonly HttpClient _http;

    public RobloxClient() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }
    public RobloxClient(HttpMessageHandler handler)
    {
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LocalRobloxManager/0.6.1");
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<RobloxProfile> GetProfileAsync(string session, CancellationToken cancellation = default)
    {
        using var request = Request(HttpMethod.Get, ProfileEndpoint, session);
        using var response = await _http.SendAsync(request, cancellation);
        CheckStatus(response);
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            var root = json.RootElement;
            long id = root.GetProperty("id").GetInt64();
            string name = root.GetProperty("name").GetString() ?? "";
            string display = root.GetProperty("displayName").GetString() ?? name;
            if (id <= 0 || name.Length is < 1 or > 60 || display.Length > 100 || (name + display).Any(char.IsControl)) throw new JsonException();
            return new(id, name, display);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { throw new UserMessageException("Roblox returned account details this version could not read. No account was saved."); }
    }

    public async Task<string> GetLaunchTicketAsync(string session, CancellationToken cancellation = default)
    {
        string? csrf = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var request = Request(HttpMethod.Post, TicketEndpoint, session);
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            request.Headers.Referrer = new Uri("https://www.roblox.com/");
            request.Headers.Add("Origin", "https://www.roblox.com");
            if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
            using var response = await _http.SendAsync(request, cancellation);
            if (attempt == 0 && response.StatusCode == HttpStatusCode.Forbidden && response.Headers.TryGetValues("x-csrf-token", out var tokens))
            {
                csrf = tokens.FirstOrDefault();
                if (csrf is null || csrf.Length > 4096 || csrf.Any(char.IsControl)) throw new UserMessageException("Roblox rejected the session. Sign in again.");
                continue;
            }
            CheckStatus(response);
            if (response.Headers.TryGetValues("rbx-authentication-ticket", out var values) && values.FirstOrDefault() is { Length: > 0 and <= 16384 } ticket && !ticket.Any(char.IsControl))
                return ticket;
            throw new UserMessageException("Roblox did not issue a launch ticket. Sign in again and complete any checks on Roblox's website.");
        }
        throw new UserMessageException("Roblox rejected the session. Sign in again.");
    }

    private static HttpRequestMessage Request(HttpMethod method, Uri endpoint, string session)
    {
        if (endpoint != ProfileEndpoint && endpoint != TicketEndpoint && endpoint != ShareEndpoint) throw new InvalidOperationException("Endpoint is not allowed.");
        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Add("Cookie", ".ROBLOSECURITY=" + SessionInput.Normalize(session));
        return request;
    }

    private static void CheckStatus(HttpResponseMessage response)
    {
        int code = (int)response.StatusCode;
        if (code is >= 200 and <= 299) return;
        if (code == 429) throw new UserMessageException("Roblox is limiting requests. Wait a minute, then try again with a longer launch delay.");
        if (code is 401 or 403) throw new UserMessageException("This session expired or needs a Roblox security check. Sign in again to refresh it.");
        if (code is >= 300 and <= 399) throw new UserMessageException("Roblox redirected this request. It was stopped to keep the session on the intended endpoint.");
        throw new UserMessageException($"Roblox could not complete the request (HTTP {code}). Try again later.");
    }

    public void Dispose() => _http.Dispose();
}
