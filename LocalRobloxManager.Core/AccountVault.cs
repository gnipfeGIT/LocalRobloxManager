using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalRobloxManager.Core;

public sealed class AccountVault(string filePath, ISessionProtector protector)
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };
    private readonly object _sync = new();
    private List<AccountRecord> _accounts = [];
    private bool _loaded;
    public string FilePath { get; } = Path.GetFullPath(filePath);
    public IReadOnlyList<AccountRecord> Accounts { get { lock (_sync) return _accounts.ToArray(); } }

    public void Load()
    {
        lock (_sync)
        {
            _loaded = false;
            if (!File.Exists(FilePath)) { _accounts = []; _loaded = true; return; }
            try
            {
                if (new FileInfo(FilePath).Length > 16 * 1024 * 1024) throw new InvalidDataException();
                var document = JsonSerializer.Deserialize<VaultDocument>(File.ReadAllText(FilePath), JsonOptions) ?? throw new InvalidDataException();
                if (document.SchemaVersion != 1 || document.Accounts is null || document.Accounts.Count > 2000) throw new InvalidDataException();
                var ids = new HashSet<long>();
                foreach (var account in document.Accounts)
                {
                    Validate(account);
                    if (!ids.Add(account.UserId)) throw new InvalidDataException();
                }
                _accounts = document.Accounts;
                _loaded = true;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
            {
                _loaded = false;
                throw new UserMessageException("The account file could not be read. It has not been changed. Restore a backup or move the file aside before starting again.");
            }
        }
    }

    public AccountRecord Upsert(RobloxProfile profile, string session)
    {
        string protectedSession = protector.Protect(SessionInput.Normalize(session));
        lock (_sync)
        {
            var old = _accounts.FirstOrDefault(a => a.UserId == profile.Id);
            var account = (old ?? new AccountRecord { UserId = profile.Id }) with
            { Username = profile.Username, DisplayName = profile.DisplayName, ProtectedSession = protectedSession };
            Validate(account);
            Replace(_accounts.Where(a => a.UserId != profile.Id).Append(account).ToList());
            return account;
        }
    }

    public void UpdateDetails(long id, string alias, string group)
    {
        lock (_sync)
        {
            var old = Find(id);
            var changed = old with { Alias = CleanLabel(alias, 60), Group = string.IsNullOrWhiteSpace(group) ? "Ungrouped" : CleanLabel(group, 40) };
            Replace(_accounts.Select(a => a.UserId == id ? changed : a).ToList());
        }
    }

    public void MarkLaunched(long id, DateTimeOffset time)
    {
        lock (_sync)
        {
            Find(id);
            Replace(_accounts.Select(a => a.UserId == id ? a with { LastLaunchedAt = time } : a).ToList());
        }
    }

    public void Remove(IReadOnlySet<long> ids) { lock (_sync) Replace(_accounts.Where(a => !ids.Contains(a.UserId)).ToList()); }
    public string ReadSession(long id) { lock (_sync) return SessionInput.Normalize(protector.Unprotect(Find(id).ProtectedSession)); }
    private AccountRecord Find(long id) => _accounts.FirstOrDefault(a => a.UserId == id) ?? throw new UserMessageException("This account is no longer in the account list.");

    private void Replace(List<AccountRecord> accounts)
    {
        if (!_loaded) throw new UserMessageException("The account file must be successfully loaded before it can be changed.");
        if (accounts.Count > 2000) throw new UserMessageException("This version supports up to 2,000 saved accounts.");
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new VaultDocument { Accounts = accounts }, JsonOptions);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { stream.Write(data); stream.Flush(true); }
            File.Move(temporary, FilePath, overwrite: true);
            _accounts = accounts;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static string CleanLabel(string value, int max)
    {
        string cleaned = value.Trim();
        if (cleaned.Length > max || cleaned.Any(char.IsControl)) throw new UserMessageException($"Use at most {max} characters and no control characters.");
        return cleaned;
    }

    private static void Validate(AccountRecord? account)
    {
        if (account is null || account.UserId <= 0 || string.IsNullOrWhiteSpace(account.Username) || account.Username.Length > 60 ||
            account.DisplayName is null || account.DisplayName.Length > 100 || account.Alias is null || account.Alias.Length > 60 ||
            account.Group is null || account.Group.Length > 40 || string.IsNullOrEmpty(account.ProtectedSession) || account.ProtectedSession.Length > 65536)
            throw new InvalidDataException();
        if ((account.Username + account.DisplayName + account.Alias + account.Group).Any(char.IsControl)) throw new InvalidDataException();
    }
}
