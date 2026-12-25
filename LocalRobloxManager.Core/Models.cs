using System.Text.Json.Serialization;

namespace LocalRobloxManager.Core;

public sealed class UserMessageException(string message) : Exception(message);

// Account records deliberately have no password, CSRF-token, or authentication-ticket fields.
public sealed record AccountRecord
{
    public long UserId { get; init; }
    public string Username { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Alias { get; init; } = "";
    public string Group { get; init; } = "Ungrouped";
    public string ProtectedSession { get; init; } = "";
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLaunchedAt { get; init; }
}

public sealed record VaultDocument
{
    public int SchemaVersion { get; init; } = 1;
    public List<AccountRecord> Accounts { get; init; } = [];
}

public sealed record RobloxProfile(long Id, string Username, string DisplayName);

public interface ISessionProtector
{
    string Protect(string session);
    string Unprotect(string protectedSession);
}

public static class SessionInput
{
    public static string Normalize(string input)
    {
        string value = input.Trim();
        const string prefix = ".ROBLOSECURITY=";
        if (value.StartsWith(prefix, StringComparison.Ordinal)) value = value[prefix.Length..];
        if (value.Length is < 16 or > 16384 || value.Any(c => c < 33 || c > 126 || c is ';' or ',' or '"' or '\\'))
            throw new UserMessageException("Enter only the .ROBLOSECURITY cookie value for an account you own.");
        return value;
    }
}

public static class BrowserOrigins
{
    public static bool IsRobloxPage(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Port == 443 && string.IsNullOrEmpty(uri.UserInfo) &&
        (uri.Host.Equals("roblox.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase));
}
