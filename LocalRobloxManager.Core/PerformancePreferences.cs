using System.Text.Json;

namespace LocalRobloxManager.Core;

public sealed record ClientTuning
{
    public int? FpsCap { get; init; }
    public bool ProtectedMain { get; init; }
    public int MemoryCapMb { get; init; }
    public int CpuReductionPercent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasLimits => MemoryCapMb != 0 || CpuReductionPercent != 0;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasProfile => HasLimits || FpsCap is not null || ProtectedMain;
    public void Validate()
    {
        PerformancePreferences.ValidateFps(FpsCap);
        if (ProtectedMain && HasLimits) throw new UserMessageException("A protected main account cannot have RAM or CPU limits. Turn main protection off to apply them.");
        if (MemoryCapMb != 0 && MemoryCapMb is < 128 or > 131072)
            throw new UserMessageException("Set RAM to 128–131072 MB, or turn the RAM cap off.");
        if (CpuReductionPercent is < 0 or > 95)
            throw new UserMessageException("Set BES CPU reduction to 1–95%, or turn CPU reduction off.");
    }
}

public sealed record PerformanceDocument
{
    public int SchemaVersion { get; init; } = 1;
    public int? GlobalFpsCap { get; init; }
    public string BesExecutable { get; init; } = "";
    public Dictionary<long, ClientTuning> Accounts { get; init; } = [];
}

public sealed class PerformancePreferences(string path)
{
    public string FilePath { get; } = Path.GetFullPath(path);
    public PerformanceDocument Current { get; private set; } = new();
    private bool _loaded;
    public ClientTuning ForAccount(long id) => Current.Accounts.GetValueOrDefault(id) ?? new();
    public void Load()
    {
        _loaded = false;
        if (!File.Exists(FilePath)) { Current = new(); _loaded = true; return; }
        try
        {
            if (new FileInfo(FilePath).Length > 2 * 1024 * 1024) throw new InvalidDataException();
            var value = JsonSerializer.Deserialize<PerformanceDocument>(File.ReadAllText(FilePath), AccountVault.JsonOptions) ?? throw new InvalidDataException();
            Validate(value); Current = value; _loaded = true;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or UserMessageException or ArgumentException)
        { throw new UserMessageException("The performance settings file could not be read and was not changed. Restore it or move performance.json aside, then reopen the manager."); }
    }

    public void Save(PerformanceDocument value)
    {
        if (!_loaded) throw new UserMessageException("Performance settings must be successfully loaded before saving.");
        Validate(value);
        AtomicFiles.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(value, AccountVault.JsonOptions));
        Current = value with { Accounts = new(value.Accounts) };
    }

    private static void Validate(PerformanceDocument value)
    {
        if (value.SchemaVersion != 1 || value.Accounts is null || value.Accounts.Count > 2000 || value.BesExecutable is null ||
            value.BesExecutable.Length > 32767 || value.BesExecutable.Any(char.IsControl)) throw new InvalidDataException();
        ValidateFps(value.GlobalFpsCap);
        foreach (var (id, tuning) in value.Accounts)
        { if (id <= 0 || tuning is null) throw new InvalidDataException(); tuning.Validate(); }
    }

    public static void ValidateFps(int? fps)
    { if (fps is not null && fps is < 5 or > 1000) throw new UserMessageException("Set FPS to 5–1000, or leave Roblox's FPS setting unchanged."); }
}

public static class AtomicFiles
{
    public static void Write(string path, ReadOnlySpan<byte> data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { stream.Write(data); stream.Flush(true); }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

public static class BesArguments
{
    public static IReadOnlyList<string> Limit(int processId, int reduction, bool warmingUp = false)
    {
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId));
        if (reduction is < 1 or > 95) throw new UserMessageException("BES CPU reduction must be 1–95%.");
        return ["pid:" + processId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            reduction.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";40;" + (warmingUp ? "10000" : "0"), "--minimize"];
    }
    public static IReadOnlyList<string> Unlimit(int processId)
    {
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId));
        return ["pid:" + processId.ToString(System.Globalization.CultureInfo.InvariantCulture), "--unlimit", "--minimize"];
    }
}
