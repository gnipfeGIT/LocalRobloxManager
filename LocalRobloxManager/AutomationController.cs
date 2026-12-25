using System.Diagnostics;
using LocalRobloxManager.Core;
using Microsoft.Win32.SafeHandles;

namespace LocalRobloxManager;

internal sealed class AutomationController(
    AutomationPreferences preferences,
    Func<bool> canAct,
    Func<long, LaunchTarget, ClientIdentity, CancellationToken, Task<ClientIdentity>> reconnect,
    Action<long, string> report) : IAsyncDisposable
{
    private sealed class Session(long id, ClientIdentity identity, LaunchTarget target)
    {
        public long Id = id;
        public ClientIdentity Identity = identity;
        public LaunchTarget Target = target;
        public SafeProcessHandle Guard = VerifiedClientHandle.Open(identity, false);
        public ClientLogMonitor Log = new(identity);
        public ReconnectSchedule Retry = new();
        public DateTimeOffset Since = new(identity.StartTimeUtc), NextZoom;
        public bool Stopped;
        public string ZoomStatus = "";
        public void Dispose() { Log.Dispose(); Guard.Dispose(); }
    }
    private readonly Dictionary<long, Session> _sessions = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CameraZoomInput _camera = new();
    private bool _disposed;
    public bool Paused { get; private set; }
    public void SetPaused(bool paused) => Paused = paused;
    public void Stop(long id)
    {
        if (_sessions.TryGetValue(id, out var session)) { session.Stopped = true; session.Retry.Pause("Stopped by the manager."); report(id, "Automation stopped"); }
    }
    public async Task TrackAsync(long id, ClientIdentity identity, LaunchTarget target)
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return;
            if (_sessions.Remove(id, out var previous)) previous.Dispose();
            var session = new Session(id, identity, target); session.NextZoom = DateTimeOffset.UtcNow.AddMinutes(preferences.ForAccount(id).ZoomIntervalMinutes);
            _sessions[id] = session;
        }
        finally { _gate.Release(); }
    }
    public async Task ConfigureAsync(IEnumerable<long> ids)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (long id in ids)
            {
                if (!_sessions.TryGetValue(id, out var session)) { report(id, "Armed for next tracked launch"); continue; }
                bool resume = session.Stopped || session.Retry.PausedReason is not null;
                session.Stopped = false; session.Retry.Reset(); session.Since = DateTimeOffset.UtcNow;
                if (resume) session.Retry.Queue(session.Since, preferences.ForAccount(id));
                session.Log.Dispose(); session.Log = new(session.Identity); session.ZoomStatus = "";
                session.NextZoom = session.Since.AddMinutes(preferences.ForAccount(id).ZoomIntervalMinutes);
            }
        }
        finally { _gate.Release(); }
    }
    public async Task TickAsync()
    {
        if (_disposed || !await _gate.WaitAsync(0)) return;
        try
        {
            int attachmentBudget = 4;
            foreach (var session in _sessions.Values.ToArray())
            {
                if (_disposed) break;
                var options = preferences.ForAccount(session.Id); if (!options.Enabled || session.Stopped) continue;
                bool alive = VerifiedClientHandle.IsAlive(session.Guard); var now = DateTimeOffset.UtcNow;
                bool attachDue = session.Log.NeedsAttach(now);
                if ((alive || session.Log.Attached) && (!attachDue || attachmentBudget > 0))
                {
                    if (attachDue) attachmentBudget--;
                    var signals = await Task.Run(() => session.Log.Poll(session.Since, now), _lifetime.Token);
                    foreach (var signal in signals) session.Retry.Signal(signal, now, options);
                }
                session.Retry.Tick(now);
                if (!alive && options.RestartOnExit) session.Retry.Queue(now, options);
                if (Paused) { report(session.Id, "Automation globally paused"); continue; }
                if (session.Retry.PausedReason is { } paused) { report(session.Id, "Paused: " + paused); continue; }
                if (options.AutoReconnect && canAct() && session.Retry.BeginAttempt(now, options))
                {
                    report(session.Id, $"Reconnect attempt {session.Retry.Attempts}/{options.RetryLimit}");
                    try
                    {
                        var next = await reconnect(session.Id, session.Target, session.Identity, _lifetime.Token);
                        var nextGuard = VerifiedClientHandle.Open(next, false);
                        session.Log.Dispose(); session.Guard.Dispose(); session.Identity = next;
                        session.Guard = nextGuard; session.Log = new(next); session.Since = new(next.StartTimeUtc);
                        session.NextZoom = DateTimeOffset.UtcNow.AddMinutes(options.ZoomIntervalMinutes); session.ZoomStatus = "";
                    }
                    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested || !canAct()) { session.Retry.Pause("Reconnect cancelled."); }
                    catch (Exception error) when (error is HttpRequestException or TimeoutException or OperationCanceledException)
                    { session.Retry.Queue(DateTimeOffset.UtcNow, options); }
                    catch (Exception error) { session.Retry.Pause(FriendlyErrors.Describe(error)); }
                    Report(session, options); break; // At most one reconnect launch at a time.
                }
                if (options.AntiAfk && alive && session.Retry.Due is null && now >= session.NextZoom && canAct())
                {
                    var snapshot = ClientProcesses.Read(session.Identity);
                    if (snapshot is { WindowHandle: var hwnd } && hwnd != IntPtr.Zero)
                    {
                        try
                        {
                            session.ZoomStatus = await _camera.ZoomAsync(new(session.Identity, hwnd), options,
                                () => !_disposed && !Paused && !session.Stopped && preferences.ForAccount(session.Id).AntiAfk && canAct(), _lifetime.Token);
                            session.NextZoom = DateTimeOffset.UtcNow.AddSeconds(session.ZoomStatus.Contains("pair", StringComparison.OrdinalIgnoreCase) ? options.ZoomIntervalMinutes * 60 : 10);
                        }
                        catch (OperationCanceledException) { session.ZoomStatus = "Zoom cancelled"; }
                        catch (Exception error) { session.ZoomStatus = FriendlyErrors.Describe(error); session.NextZoom = DateTimeOffset.UtcNow.AddSeconds(30); }
                    }
                }
                Report(session, options);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            foreach (var session in _sessions.Values) { session.Retry.Pause(FriendlyErrors.Describe(error)); report(session.Id, "Automation paused: " + FriendlyErrors.Describe(error)); }
        }
        finally { _gate.Release(); }
    }
    private void Report(Session session, AccountAutomation options)
    {
        var parts = new List<string>();
        if (session.Retry.PausedReason is { } paused) parts.Add("Paused: " + paused);
        else if (session.Retry.Due is { } due) parts.Add($"Reconnect in {Math.Max(0, (int)(due - DateTimeOffset.UtcNow).TotalSeconds)}s · attempt {session.Retry.Attempts + 1}/{options.RetryLimit}");
        else if (options.AutoReconnect) parts.Add(session.Log.Attached ? "Reconnect watching own log / process" : options.RestartOnExit ? "Exit watcher active; disconnect log not verified" : "Reconnect waiting for a verified client log");
        if (options.AntiAfk) parts.Add(session.ZoomStatus.Length == 0 ? $"Zoom pair every {options.ZoomIntervalMinutes}m" : session.ZoomStatus);
        report(session.Id, string.Join(" · ", parts));
    }
    public async ValueTask DisposeAsync()
    {
        _disposed = true; Paused = true; _lifetime.Cancel();
        await _gate.WaitAsync();
        try { foreach (var session in _sessions.Values) session.Dispose(); _sessions.Clear(); }
        finally { _gate.Release(); _lifetime.Dispose(); }
    }
}
