using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalRobloxManager.Core;

public enum ZoomInputMode { IdleForeground, Background }
public sealed record AccountAutomation
{
    public bool AutoReconnect { get; init; }
    public bool RestartOnExit { get; init; } = true;
    public int ReconnectDelaySeconds { get; init; } = 30;
    public int RetryLimit { get; init; } = 5;
    public bool AntiAfk { get; init; }
    public int ZoomIntervalMinutes { get; init; } = 10;
    public int IdleSeconds { get; init; } = 60;
    public ZoomInputMode ZoomMode { get; init; }
    [JsonIgnore] public bool Enabled => AutoReconnect || AntiAfk;
    public void Validate()
    {
        if (ReconnectDelaySeconds is < 15 or > 600 || RetryLimit is < 1 or > 20 || ZoomIntervalMinutes is < 1 or > 15 || IdleSeconds is < 10 or > 600 || !Enum.IsDefined(ZoomMode))
            throw new UserMessageException("Use reconnect delay 15–600 seconds, 1–20 retries, zoom interval 1–15 minutes and PC-idle threshold 10–600 seconds.");
    }
}
public sealed record AutomationDocument
{
    public int SchemaVersion { get; init; } = 1;
    public Dictionary<long, AccountAutomation> Accounts { get; init; } = [];
}
public sealed class AutomationPreferences(string path)
{
    public AutomationDocument Current { get; private set; } = new();
    private bool _loaded;
    public AccountAutomation ForAccount(long id) => Current.Accounts.GetValueOrDefault(id) ?? new();
    public void Load()
    {
        _loaded = false;
        if (!File.Exists(path)) { Current = new(); _loaded = true; return; }
        try
        {
            if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException();
            var value = JsonSerializer.Deserialize<AutomationDocument>(File.ReadAllText(path), AccountVault.JsonOptions) ?? throw new InvalidDataException();
            Validate(value); Current = value; _loaded = true;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or UserMessageException)
        { throw new UserMessageException("automation.json is invalid and was not changed. Restore it or move it aside before reopening the manager."); }
    }
    public void Save(AutomationDocument value)
    {
        if (!_loaded) throw new UserMessageException("Automation preferences must load successfully before saving.");
        Validate(value); AtomicFiles.Write(path, JsonSerializer.SerializeToUtf8Bytes(value, AccountVault.JsonOptions)); Current = value with { Accounts = new(value.Accounts) };
    }
    private static void Validate(AutomationDocument value)
    {
        if (value.SchemaVersion != 1 || value.Accounts is null || value.Accounts.Count > 2000) throw new InvalidDataException();
        foreach (var (id, settings) in value.Accounts) { if (id <= 0 || settings is null) throw new InvalidDataException(); settings.Validate(); }
    }
}

public enum ClientLogSignal { None, NetworkFailure, Connected, Teleport, IntentionalLeave, Blocked }
public static class ClientLogSignals
{
    // Only native log categories are accepted, never game-script Output/Warning text.
    public static ClientLogSignal Parse(string line, DateTimeOffset since, DateTimeOffset now)
    {
        if (line.Length > 8192) return ClientLogSignal.None;
        int comma = line.IndexOf(',');
        if (comma < 20 || !DateTimeOffset.TryParse(line[..comma], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var stamp) || stamp < since || stamp < now.AddMinutes(-5) || stamp > now.AddSeconds(5)) return ClientLogSignal.None;
        int open = line.IndexOf('[', comma), close = open < 0 ? -1 : line.IndexOf(']', open);
        if (close < 0) return ClientLogSignal.None;
        string tag = line[(open + 1)..close], message = line[(close + 1)..].Trim();
        if (tag is "FLog::TeleportService" or "FLog::GameJoinUtil" && message.Contains("teleport", StringComparison.OrdinalIgnoreCase)) return ClientLogSignal.Teleport;
        if (tag is not ("FLog::Network" or "DFLog::NetworkClient" or "FLog::NetworkClient")) return ClientLogSignal.None;
        if (message.StartsWith("Connection accepted from ", StringComparison.Ordinal) || message.StartsWith("Replicator created for player ", StringComparison.Ordinal)) return ClientLogSignal.Connected;
        const string prefix = "Sending disconnect with reason";
        if (message.StartsWith(prefix, StringComparison.Ordinal))
        {
            string value = message[prefix.Length..].TrimStart(' ', ':');
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int code)) return ClientLogSignal.None;
            return code switch { 277 or 279 or 529 => ClientLogSignal.NetworkFailure, 285 => ClientLogSignal.IntentionalLeave, _ => ClientLogSignal.Blocked };
        }
        if (message == "Client has been disconnected with reason: Disconnected from game, please reconnect") return ClientLogSignal.NetworkFailure;
        return ClientLogSignal.None;
    }
}

public sealed class ReconnectSchedule
{
    public int Attempts { get; private set; }
    public DateTimeOffset? Due { get; private set; }
    public string? PausedReason { get; private set; }
    private DateTimeOffset _ignoreUntil;
    private DateTimeOffset? _connectedSince;
    public void Signal(ClientLogSignal signal, DateTimeOffset now, AccountAutomation options)
    {
        if (signal == ClientLogSignal.Blocked) { Pause("Roblox reported a non-network disconnect; review the client before resuming."); return; }
        if (signal == ClientLogSignal.IntentionalLeave) { Pause("Intentional leave detected."); return; }
        if (PausedReason is not null) return;
        if (signal == ClientLogSignal.Connected) { Due = null; _connectedSince ??= now; }
        if (signal == ClientLogSignal.Teleport) { Due = null; _ignoreUntil = now.AddSeconds(90); _connectedSince = null; }
        if (signal == ClientLogSignal.NetworkFailure) Queue(now, options);
    }
    public void Queue(DateTimeOffset now, AccountAutomation options)
    {
        _connectedSince = null;
        if (!options.AutoReconnect || PausedReason is not null || Due is not null) return;
        if (Attempts >= options.RetryLimit) { Pause("Reconnect retry limit reached."); return; }
        Due = (now < _ignoreUntil ? _ignoreUntil : now).AddSeconds(Math.Min(600, options.ReconnectDelaySeconds * Math.Pow(2, Math.Min(Attempts, 5))));
    }
    public bool BeginAttempt(DateTimeOffset now, AccountAutomation options)
    {
        if (!options.AutoReconnect || PausedReason is not null || Due is null || now < Due || Attempts >= options.RetryLimit) return false;
        Attempts++; Due = null; _connectedSince = null; return true;
    }
    public void Tick(DateTimeOffset now) { if (_connectedSince is { } connected && now - connected >= TimeSpan.FromMinutes(5)) Attempts = 0; }
    public void Pause(string reason) { PausedReason = reason; Due = null; _connectedSince = null; }
    public void Reset() { Attempts = 0; Due = null; PausedReason = null; _ignoreUntil = default; _connectedSince = null; }
}

public sealed class PhysicalIdleClock
{
    private readonly Queue<uint> _injected = [];
    private uint? _physical;
    public void RecordInjection(uint tick) { _injected.Enqueue(tick); while (_injected.Count > 32) _injected.Dequeue(); }
    public TimeSpan Observe(uint currentTick, uint lastInputTick)
    {
        if (_physical is null || !_injected.Contains(lastInputTick)) _physical = lastInputTick;
        return TimeSpan.FromMilliseconds(unchecked(currentTick - _physical.Value));
    }
}
