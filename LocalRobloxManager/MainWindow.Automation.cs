using System.Windows;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

public partial class MainWindow
{
    private long? _runningRecoveryId;
    private void UpdateAutomationLabels()
    {
        foreach (var row in Accounts)
        {
            var options = _automationPreferences.ForAccount(row.Id);
            if (!options.Enabled) row.AutomationText = "";
            else if (row.AutomationText.Length == 0) row.AutomationText = "Automation saved · armed after a launch through this manager";
        }
    }
    private async void Automation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _exiting) return;
        var selected = Selected().ToArray();
        if (selected.Length == 0) { StatusMessage = "Select accounts before opening Automation."; return; }
        var initial = _automationPreferences.ForAccount(selected[0].Id);
        var window = new AutomationWindow(selected.Length, initial, selected.Any(row => _automationPreferences.ForAccount(row.Id) != initial), _demo) { Owner = this };
        if (window.ShowDialog() != true) return;
        var affected = selected.Where(row => selected.Length == 1 || !TuningFor(row.Id).ProtectedMain).ToArray();
        if (_demo)
        {
            foreach (var row in affected) row.AutomationText = "Preview: " + AutomationWindow.Describe(window.Settings);
            StatusMessage = "Demo automation preview; no real settings, input or clients were changed."; return;
        }
        IsBusy = true;
        try
        {
            var profiles = new Dictionary<long, AccountAutomation>(_automationPreferences.Current.Accounts);
            foreach (var row in affected) { if (window.Settings.Enabled) profiles[row.Id] = window.Settings; else profiles.Remove(row.Id); row.AutomationText = ""; }
            _automationPreferences.Save(_automationPreferences.Current with { Accounts = profiles });
            await _automation.ConfigureAsync(affected.Select(row => row.Id)); UpdateAutomationLabels();
            StatusMessage = $"Automation saved for {affected.Length} account(s); {selected.Length - affected.Length} protected main(s) skipped. Watch status appears below each account.";
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!_closed) IsBusy = false; }
    }
    private void PauseAutomation_Click(object sender, RoutedEventArgs e)
    {
        _automation.SetPaused(!_automation.Paused);
        if (_automation.Paused && _runningRecoveryId is not null) _queue?.Cancel();
        PauseAutomationButton.Content = _automation.Paused ? "Resume automation" : "Pause automation";
        StatusMessage = _automation.Paused ? "Automation paused. No new reconnect or camera input will be sent." : "Automation resumed. Accounts paused by a disconnect restriction need Automation → Save & resume or a new manual launch.";
    }
    private async Task<ClientIdentity> LaunchOneAsync(AccountRow row, LaunchTarget destination, CancellationToken token, bool trackAutomation)
    {
        if (destination.FollowUserId == row.Id) throw new UserMessageException("An account cannot follow itself. Deselect the target player's account, then launch the others.");
        string session = _vault.ReadSession(row.Id);
        var resolved = await _client.ResolveTargetAsync(destination, session, token);
        string ticket = await _client.GetLaunchTicketAsync(session, token);
        long tracker = Random.Shared.NextInt64(100000000000L, 999999999999L);
        FpsLaunchLease? lease = null;
        try
        {
            if (_performance.ForAccount(row.Id).FpsCap is { } fps) _fpsLease = lease = _fpsSettings.StageLaunch(fps);
            row.Identity = await _processes.StartAsync(resolved, ticket, tracker, token);
            if (lease is not null && row.Identity is { } starting && !_exiting)
            {
                var until = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < until && !_exiting && ClientProcesses.Read(starting) is { WindowHandle: var hwnd } && hwnd == IntPtr.Zero) await Task.Delay(500, token);
                await Task.Delay(3000, token);
            }
        }
        finally { try { lease?.Dispose(); } finally { if (ReferenceEquals(_fpsLease, lease)) _fpsLease = null; } }
        token.ThrowIfCancellationRequested();
        if (_closed || _exiting) throw new OperationCanceledException(token);
        if (row.Identity is not { } identity) { row.Status = "Sent · untracked"; throw new UserMessageException("Launch sent, but no matching Roblox client was found. Automation and further launches were stopped; check Roblox manually."); }
        row.Status = "Running"; _vault.MarkLaunched(row.Id, DateTimeOffset.UtcNow);
        await _resources.ApplyAsync(row.Id, identity, _performance.ForAccount(row.Id), _performance.Current.BesExecutable, warmingUp: true);
        if (trackAutomation)
        {
            try { await _automation.TrackAsync(row.Id, identity, destination); }
            catch (Exception error) { row.AutomationText = "Automation unavailable: " + FriendlyErrors.Describe(error); }
        }
        return identity;
    }
    private async Task<ClientIdentity> ReconnectClientAsync(long id, LaunchTarget destination, ClientIdentity previous, CancellationToken cancellation)
    {
        if (_busy || _exiting || _closed || _demo || _automation.Paused) throw new OperationCanceledException(cancellation);
        var row = Accounts.FirstOrDefault(row => row.Id == id) ?? throw new UserMessageException("This account was removed; reconnect stopped.");
        _runningRecoveryId = id; _queue = CancellationTokenSource.CreateLinkedTokenSource(cancellation); IsBusy = true;
        try
        {
            var token = _queue.Token;
            StatusMessage = "Reconnecting " + row.Handle + " to its last launch destination…";
            await _resources.ClearAsync(id);
            if (ClientProcesses.StillExists(previous))
            {
                ClientProcesses.Close(previous);
                for (int i = 0; i < 20 && ClientProcesses.StillExists(previous); i++) await Task.Delay(250, token);
                if (ClientProcesses.StillExists(previous)) throw new UserMessageException("The disconnected client did not close. Reconnect paused.");
            }
            row.Identity = null; row.ResetMetrics(); row.Status = "Reconnecting…";
            var identity = await LaunchOneAsync(row, destination, token, trackAutomation: false);
            StatusMessage = "Reconnect launch sent for " + row.Handle + ". In-game joining remains unverified.";
            return identity;
        }
        finally
        {
            _queue.Dispose(); _queue = null; _runningRecoveryId = null;
            if (!_closed) { IsBusy = false; UpdatePerformanceLabels(); }
        }
    }
}
