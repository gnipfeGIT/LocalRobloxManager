using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly bool _demo;
    private readonly AccountVault _vault;
    private readonly RobloxClient _client = new();
    private readonly ClientProcesses _processes = new();
    private readonly MultiClientCompatibility _compatibility = new();
    private readonly PerformanceController _resources = new();
    private readonly PerformancePreferences _performance;
    private readonly AutomationPreferences _automationPreferences;
    private readonly AutomationController _automation;
    private readonly RobloxFpsSettings _fpsSettings;
    private readonly Dictionary<long, ClientTuning> _demoProfiles = [];
    private ClientTuning TuningFor(long id) => _demo ? _demoProfiles.GetValueOrDefault(id) ?? new() : _performance.ForAccount(id);
    private FpsLaunchLease? _fpsLease;
    private WindowManagerWindow? _windowManager;
    private bool _followMode;
    private string _gameDestination = "", _followUsername = "";
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private CancellationTokenSource? _queue;
    private bool _busy;
    private bool _closed;
    private bool _exiting;
    private bool _allowExit;
    private bool _changingGroups;
    private bool _changingCompatibility;
    private string? _groupFilter;
    private string _statusMessage = "Ready. Add an account to get started.";
    public ObservableCollection<AccountRow> Accounts { get; } = [];
    public ObservableCollection<GroupItem> Groups { get; } = [];
    public ICollectionView AccountsView { get; }
    public int TotalCount => Accounts.Count;
    public int SelectedCount => Accounts.Count(a => a.IsSelected);
    public int RunningCount => Accounts.Count(a => a.IsRunning);
    public Visibility DemoVisibility => _demo ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyVisibility => AccountsView.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    public string EmptyTitle => Accounts.Count == 0 ? "Your accounts start here" : "No matching accounts";
    public string EmptyMessage => Accounts.Count == 0 ? "Add an account to save its sign-in session. Your password stays out of account storage." : "Try another search or choose a different group.";
    public bool IsIdle => !_busy;
    public bool IsBusy { get => _busy; private set { _busy = value; NotifyCapabilities(); } }
    public bool CanUseRealAccounts => !_busy && !_demo;
    public bool CanLaunch => !_busy && !_demo && SelectedCount > 0;
    public bool CanEditOne => !_busy && SelectedCount == 1;
    public bool CanRefreshOne => CanEditOne && !_demo;
    public bool CanCheck => !_busy && !_demo && SelectedCount > 0;
    public bool CanShowOne => !_busy && !_demo && SelectedCount == 1 && Selected().Single().Identity is not null;
    public bool CanClose => !_busy && !_demo && Selected().Any(a => a.Identity is not null);
    public bool CanRemove => !_busy && SelectedCount > 0;
    public bool CanChangeCompatibility => !_busy && !_demo;
    public bool CanCancelQueue => _queue is not null && !_queue.IsCancellationRequested;
    public string LaunchButtonText => SelectedCount > 0 ? $"Launch selected ({SelectedCount})" : "Launch selected";
    public string StatusMessage { get => _statusMessage; private set { _statusMessage = value; Changed(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));

    public MainWindow(bool demo)
    {
        _demo = demo;
        _vault = new AccountVault(Path.Combine(App.DataDirectory, "accounts.json"), new WindowsSessionProtector());
        _performance = new PerformancePreferences(Path.Combine(App.DataDirectory, "performance.json"));
        _automationPreferences = new AutomationPreferences(Path.Combine(App.DataDirectory, "automation.json"));
        _automation = new AutomationController(_automationPreferences,
            () => !_busy && !_exiting && !_closed && !_demo && IsEnabled && _windowManager?.IsArranging != true,
            ReconnectClientAsync, (id, message) => { if (!_closed && Accounts.FirstOrDefault(row => row.Id == id) is { } row) row.AutomationText = message; });
        _fpsSettings = new RobloxFpsSettings(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "GlobalBasicSettings_13.xml"), Path.Combine(App.DataDirectory, "Backups", "FPS"));
        AccountsView = CollectionViewSource.GetDefaultView(Accounts);
        AccountsView.Filter = Filter;
        AccountsView.SortDescriptions.Add(new SortDescription(nameof(AccountRow.Title), ListSortDirection.Ascending));
        InitializeComponent();
        DataContext = this;
        { _vault.Load(); _performance.Load(); _automationPreferences.Load(); _fpsSettings.RecoverPendingLaunch(); SyncRecords(); }
        RebuildGroups();
        _timer.Tick += (_, _) => UpdateClients();
        _timer.Start();
        Closing += OnClosing;
    }

    private IEnumerable<AccountRow> Selected() => Accounts.Where(a => a.IsSelected);
    private bool Filter(object value)
    {
        if (value is not AccountRow row) return false;
        string query = SearchBox?.Text.Trim() ?? "";
        return (_groupFilter is null || row.Group == _groupFilter) &&
            (query.Length == 0 || (row.Title + " " + row.Record.Username + " " + row.Group).Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void AddRow(AccountRow row)
    {
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AccountRow.IsSelected)) NotifyCapabilities(); };
        Accounts.Add(row);
    }
    private void SyncRecords()
    {
        var stored = _vault.Accounts;
        foreach (var row in Accounts.Where(row => stored.All(a => a.UserId != row.Id)).ToArray()) Accounts.Remove(row);
        foreach (var record in stored)
        {
            if (Accounts.FirstOrDefault(a => a.Id == record.UserId) is { } row) row.ReplaceRecord(record);
            else AddRow(new(record));
        }
        AccountsView.Refresh(); RebuildGroups(); NotifyCapabilities();
        UpdatePerformanceLabels();
        UpdateAutomationLabels();
    }
    private void RebuildGroups()
    {
        string? followSelection = FollowSavedUsers.SelectedItem as string;
        FollowSavedUsers.ItemsSource = Accounts.Select(row => row.Record.Username).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        FollowSavedUsers.SelectedItem = followSelection;
        _changingGroups = true;
        Groups.Clear(); Groups.Add(new(null, "All accounts", Accounts.Count));
        foreach (var group in Accounts.GroupBy(a => a.Group).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)) Groups.Add(new(group.Key, group.Key, group.Count()));
        GroupList.SelectedItem = Groups.FirstOrDefault(g => g.Group == _groupFilter) ?? Groups[0];
        _groupFilter = (GroupList.SelectedItem as GroupItem)?.Group;
        _changingGroups = false;
        AccountsView.Refresh(); Changed(nameof(EmptyVisibility)); Changed(nameof(EmptyTitle)); Changed(nameof(EmptyMessage));
    }
    private void NotifyCapabilities()
    {
        foreach (string name in new[] { nameof(TotalCount), nameof(SelectedCount), nameof(RunningCount), nameof(IsIdle), nameof(IsBusy), nameof(CanUseRealAccounts), nameof(CanLaunch), nameof(CanEditOne), nameof(CanRefreshOne), nameof(CanCheck), nameof(CanShowOne), nameof(CanClose), nameof(CanRemove), nameof(CanChangeCompatibility), nameof(CanCancelQueue), nameof(LaunchButtonText), nameof(EmptyVisibility), nameof(EmptyTitle), nameof(EmptyMessage) }) Changed(name);
    }
    private void Search_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    { foreach (var row in Accounts) row.IsSelected = false; AccountsView.Refresh(); NotifyCapabilities(); }
    private void Group_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_changingGroups) return;
        _groupFilter = (GroupList.SelectedItem as GroupItem)?.Group;
        foreach (var row in Accounts) row.IsSelected = false;
        AccountsView.Refresh(); NotifyCapabilities();
    }
    private void SelectVisible_Click(object sender, RoutedEventArgs e) { foreach (AccountRow row in AccountsView) row.IsSelected = true; }
    private void ClearSelection_Click(object sender, RoutedEventArgs e) { foreach (var row in Accounts) row.IsSelected = false; }

    private async void Performance_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _exiting) return;
        var selected = Selected().ToArray();
        ClientTuning initial = selected.Length == 0 ? new() : TuningFor(selected[0].Id);
        int? currentFps = null;
        if (!_demo) { try { currentFps = _fpsSettings.ReadCap(); } catch { /* RAM/CPU controls remain available if FPS XML needs repair. */ } }
        var dialog = new PerformanceWindow(selected.Length, initial,
            selected.Any(row => TuningFor(row.Id) != initial), _performance.Current, currentFps, _fpsSettings.CanRestore, _demo) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (_demo)
        {
            if (dialog.ApplyToSelected) foreach (var row in selected.Where(row => selected.Length == 1 || !TuningFor(row.Id).ProtectedMain))
            { _demoProfiles[row.Id] = dialog.Tuning; row.PerformanceText = "Preview: " + FormatTuning(dialog.Tuning); }
            StatusMessage = "Demo performance preview only. No settings files, Roblox clients, or BES processes were changed.";
            return;
        }
        IsBusy = true;
        try
        {
            if (dialog.RestoreFps)
            {
                if (ClientProcesses.RobloxIsRunning()) throw new UserMessageException("Close all Roblox clients before restoring the original shared FPS setting.");
                _performance.Save(_performance.Current with { GlobalFpsCap = null });
                _fpsSettings.Restore();
                StatusMessage = "Original FPS setting restored. Other Roblox settings were preserved.";
                return;
            }
            var profiles = new Dictionary<long, ClientTuning>(_performance.Current.Accounts);
            var affected = selected.Where(row => selected.Length == 1 || !_performance.ForAccount(row.Id).ProtectedMain).ToArray();
            if (dialog.ApplyToSelected)
                foreach (var row in affected) { if (dialog.Tuning.HasProfile) profiles[row.Id] = dialog.Tuning; else profiles.Remove(row.Id); }
            _performance.Save(_performance.Current with { Accounts = profiles, GlobalFpsCap = null, BesExecutable = dialog.BesPath });
            var errors = new List<string>();
            string fpsMessage = $" FPS targets apply on next launch. {selected.Length - affected.Length} protected main(s) skipped.";
            if (dialog.ApplyToSelected)
            {
                foreach (var row in affected)
                {
                    if (_exiting || _closed) return;
                    if (row.Identity is not { } identity) continue;
                    try { await _resources.ApplyAsync(row.Id, identity, dialog.Tuning, dialog.BesPath); }
                    catch (Exception error) { errors.Add(row.Handle + ": " + FriendlyErrors.Describe(error)); }
                }
                if (_exiting || _closed) return;
            }
            UpdatePerformanceLabels();
            StatusMessage = "Performance options saved." + fpsMessage + (dialog.ApplyToSelected ? " RAM applies to tracked clients; BES requests can be checked in BES." : "") + (errors.Count > 0 ? " Some limits were not applied." : "");
            if (errors.Count > 0) MessageBox.Show(this, string.Join("\n\n", errors), "Performance controls", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) { ShowError(error); }
        finally { if (!_closed) { IsBusy = false; UpdatePerformanceLabels(); } }
    }
    private static string FormatTuning(ClientTuning tuning)
    {
        var parts = new List<string>();
        if (tuning.ProtectedMain) parts.Add("Protected main");
        if (tuning.FpsCap is { } fps) parts.Add($"FPS target {fps} (next launch, unverified)");
        if (tuning.MemoryCapMb != 0) parts.Add($"RAM {tuning.MemoryCapMb} MB");
        if (tuning.CpuReductionPercent != 0) parts.Add($"BES −{tuning.CpuReductionPercent}%");
        return parts.Count == 0 ? "Normal Roblox settings" : string.Join(" · ", parts);
    }
    private void UpdatePerformanceLabels()
    {
        if (_demo) return;
        foreach (var row in Accounts)
        {
            string active = _resources.Describe(row.Id);
            var saved = _performance.ForAccount(row.Id);
            string fpsText = saved.FpsCap is { } fps ? $"FPS launch target {fps} (unverified) · " : "";
            row.PerformanceText = active.Length != 0 ? fpsText + active : !saved.HasProfile ? "" :
                (row.Identity is null ? "Next launch: " : "Profile: ") + FormatTuning(saved);
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e) => SignIn(null);
    private void Refresh_Click(object sender, RoutedEventArgs e) { if (Selected().SingleOrDefault() is { } row) SignIn(row.Id); }
    private void SignIn(long? expectedUser)
    {
        if (_demo || _busy) return;
        try
        {
            var dialog = new SignInWindow(_client, expectedUser) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.Result is { } result) SaveSignIn(result);
        }
        catch (Exception error) { ShowError(error); }
    }
    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_demo || _busy) return;
        try
        {
            var dialog = new ImportSessionWindow(_client) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.Result is { } result) SaveSignIn(result);
        }
        catch (Exception error) { ShowError(error); }
    }
    private void SaveSignIn(SignedInSession result)
    {
        _vault.Upsert(result.Profile, result.Session);
        SyncRecords();
        if (Accounts.FirstOrDefault(a => a.Id == result.Profile.Id) is { } row) row.Status = "Ready";
        StatusMessage = "Saved @" + result.Profile.Username + "'s session. No password was collected by the manager.";
    }
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Selected().SingleOrDefault() is not { } row) return;
        var dialog = new EditAccountWindow(row.Record) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            if (_demo) { row.ReplaceRecord(row.Record with { Alias = dialog.Alias, Group = string.IsNullOrWhiteSpace(dialog.Group) ? "Ungrouped" : dialog.Group }); RebuildGroups(); AccountsView.Refresh(); }
            else { _vault.UpdateDetails(row.Id, dialog.Alias, dialog.Group); SyncRecords(); }
            StatusMessage = "Account details saved.";
        }
        catch (Exception error) { ShowError(error); }
    }
    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (!CanCheck) return;
        IsBusy = true; var selected = Selected().ToArray();
        try
        {
            int valid = 0;
            foreach (var row in selected)
            {
                try
                {
                    var profile = await _client.GetProfileAsync(_vault.ReadSession(row.Id));
                    if (profile.Id != row.Id) throw new UserMessageException("The session belongs to a different account. Refresh sign-in.");
                    if (!row.IsRunning) row.Status = "Ready";
                    valid++;
                }
                catch (Exception error) { row.Status = "Check failed"; StatusMessage = FriendlyErrors.Describe(error); }
                if (_closed) return;
                if (selected.Length > 1) await Task.Delay(750);
            }
            StatusMessage = $"Session check complete: {valid} of {selected.Length} ready. Use Refresh sign-in for expired sessions.";
        }
        finally { if (!_closed) IsBusy = false; }
    }

    private void LaunchMode_Changed(object sender, RoutedEventArgs e)
    {
        if (PlaceInput is null || FollowSavedUsers is null || FollowMode is null) return;
        bool follow = FollowMode.IsChecked == true;
        if (follow == _followMode) return;
        if (_followMode) _followUsername = PlaceInput.Text; else _gameDestination = PlaceInput.Text;
        _followMode = follow; PlaceInput.Text = follow ? _followUsername : _gameDestination;
        DestinationLabel.Text = follow ? "Username to follow (not display name)" : "Place ID, game or private-server link";
        JobLabel.Text = follow ? "Choose a saved username (optional)" : "Server Job ID (optional)";
        JobInput.Visibility = follow ? Visibility.Collapsed : Visibility.Visible;
        FollowSavedUsers.Visibility = follow ? Visibility.Visible : Visibility.Collapsed;
        StatusMessage = follow ? "Select the accounts that should join, then type or choose the player to follow. Roblox join permissions apply." : "Paste a Place ID, game link, or private-server invite. Leave Job ID empty for private links.";
    }
    private void FollowSavedUsers_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    { if (_followMode && FollowSavedUsers.SelectedItem is string username) PlaceInput.Text = username; }
    private async void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (!CanLaunch) return;
        LaunchTarget? target = null; string? followUsername = null;
        if (!int.TryParse(DelayInput.Text, out int delay) || delay is < 2 or > 120)
        { ShowError(new UserMessageException("Set the delay between launches to 2–120 seconds.")); return; }
        try { if (_followMode) followUsername = LaunchTarget.Username(PlaceInput.Text); else target = LaunchTarget.Parse(PlaceInput.Text, JobInput.Text); }
        catch (Exception error) { ShowError(error); return; }
        var selected = Selected().ToArray();
        var launched = new List<ClientIdentity>();
        _queue = new CancellationTokenSource(); var token = _queue.Token; IsBusy = true;
        int completed = 0; bool paused = false;
        try
        {
            if (followUsername is not null)
            {
                StatusMessage = "Looking up the Roblox username…";
                var player = await _client.ResolveUsernameAsync(followUsername, token);
                target = LaunchTarget.Follow(player.Id);
            }
            var destination = target ?? throw new UserMessageException("Choose a launch destination.");
            for (int i = 0; i < selected.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var row = selected[i];
                if (row.Identity is { } existing && ClientProcesses.Read(existing) is not null)
                { StatusMessage = "Skipped @" + row.Record.Username + ": its client is already running."; continue; }
                row.Status = "Launching…";
                StatusMessage = $"Launching {i + 1} of {selected.Length}: @{row.Record.Username}.";
                try
                {
                    var identity = await LaunchOneAsync(row, destination, token, trackAutomation: true);
                    launched.Add(identity); completed++;
                    UpdatePerformanceLabels();
                    if (launched.Any(p => ClientProcesses.Read(p) is null))
                    { paused = true; StatusMessage = "An earlier client closed. Queue stopped; check Roblox before continuing."; break; }
                }
                catch (OperationCanceledException) { if (row.Identity is null) row.Status = "Stopped"; throw; }
                catch (Exception error)
                {
                    if (!row.IsRunning) row.Status = "Launch failed";
                    paused = true; StatusMessage = FriendlyErrors.Describe(error) + " Queue stopped."; break;
                }
                NotifyCapabilities();
                if (i < selected.Length - 1) await Task.Delay(TimeSpan.FromSeconds(delay), token);
            }
            if (!paused) StatusMessage = $"Queue complete: {completed} client(s) launched. Existing clients were left running.";
        }
        catch (OperationCanceledException) { if (!_closed) StatusMessage = "Queue cancelled. A launch already sent to Roblox may still finish."; }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally
        {
            _queue.Dispose(); _queue = null;
            if (!_closed) { IsBusy = false; UpdateClients(); }
        }
    }

    private void CancelQueue_Click(object sender, RoutedEventArgs e) { if (_runningRecoveryId is { } id) _automation.Stop(id); _queue?.Cancel(); NotifyCapabilities(); StatusMessage = "Stopping the launch queue…"; }
    private void CloseClients_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected().Where(a => a.Identity is not null).ToArray();
        if (_busy || rows.Length == 0 || _demo) return;
        if (MessageBox.Show(this, $"Close {rows.Length} selected Roblox client(s) started and tracked by this app?", "Close selected clients", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        foreach (var row in rows) { _automation.Stop(row.Id); try { ClientProcesses.Close(row.Identity!); } catch (Exception error) { ShowError(error); } }
        UpdateClients(); StatusMessage = "Close requested for the selected tracked clients.";
    }
    private void ShowClient_Click(object sender, RoutedEventArgs e)
    { try { if (Selected().SingleOrDefault()?.Identity is { } identity) ClientProcesses.BringForward(identity); } catch (Exception error) { ShowError(error); } }
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var rows = Selected().ToArray();
        if (rows.Length == 0) return;
        if (rows.Any(a => a.IsRunning)) { ShowError(new UserMessageException("Close selected running clients before removing their saved sessions.")); return; }
        if (MessageBox.Show(this, $"Remove {rows.Length} selected saved account(s) from this manager? This does not sign them out of Roblox elsewhere.", "Remove saved accounts", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            foreach (var row in rows) _automation.Stop(row.Id);
            if (_demo) { foreach (var row in rows) Accounts.Remove(row); RebuildGroups(); NotifyCapabilities(); }
            else { _vault.Remove(rows.Select(a => a.Id).ToHashSet()); SyncRecords(); }
            StatusMessage = "Selected saved accounts removed.";
        }
        catch (Exception error) { ShowError(error); }
    }

    private async void Compatibility_Changed(object sender, RoutedEventArgs e)
    {
        if (_changingCompatibility || _demo) return;
        _changingCompatibility = true; IsBusy = true;
        try
        {
            if (MultiClientBox.IsChecked == true) { await _compatibility.EnableAsync(); StatusMessage = "Multiple-client compatibility is enabled. Roblox may still enforce additional client restrictions."; }
            else
            {
                if (ClientProcesses.RobloxIsRunning()) throw new UserMessageException("Close Roblox before changing multiple-client compatibility.");
                _compatibility.Disable(); StatusMessage = "Multiple-client compatibility is off.";
            }
        }
        catch (Exception error) { MultiClientBox.IsChecked = _compatibility.Enabled; ShowError(error); }
        finally { _changingCompatibility = false; if (!_closed) IsBusy = false; }
    }
    private void UpdateClients()
    {
        if (_demo || _closed || _exiting) return;
        _resources.PruneExited();
        foreach (var row in Accounts.Where(a => a.Identity is not null))
        {
            if (ClientProcesses.Read(row.Identity!) is { } snapshot) { row.Status = "Running"; row.SetMetrics(snapshot.Memory, snapshot.Uptime); }
            else { row.Identity = null; row.Status = "Closed"; row.ResetMetrics(); }
        }
        NotifyCapabilities();
        UpdatePerformanceLabels();
        _ = _automation.TickAsync();
    }
    private void Windows_Click(object sender, RoutedEventArgs e)
    {
        if (_exiting || _closed) return;
        if (_windowManager is { } existing) { if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal; existing.Activate(); return; }
        _windowManager = new WindowManagerWindow(_demo, () => Accounts.Where(row => row.Identity is not null).Select(row =>
            new AccountWindowLabel(row.Identity!, row.Title, row.Handle, row.Group, TuningFor(row.Id).ProtectedMain)).ToArray()) { Owner = this };
        _windowManager.Closed += (_, _) => _windowManager = null;
        _windowManager.Show();
    }
    private void About_Click(object sender, RoutedEventArgs e)
    {
        string message = "Local Roblox Manager 0.6.1\n\nAccount groups, session sign-in, a multi-account launch queue, per-account FPS launch targets, resident RAM caps and optional BES CPU reduction.\n\nNo API server, Discord integration, telemetry, password storage, automatic updates, or automatic elevation. The manager contacts Roblox to validate sessions and request launch tickets. The private sign-in browser also loads Roblox's normal web resources.\n\nSessions are protected for this Windows user. A Windows reinstall may make them unreadable.\n\nPerformance controls target clients launched and tracked by this manager. FPS launch targets use a temporary shared setting; independent live FPS limits are experimental and unverified. RAM caps cover resident working-set memory, not committed memory or VRAM. BES requests must be checked in BES; Roblox may deny them. RAM / CPU limits are cleared when the manager exits. BES may remain in the system tray.\n\nData folder:\n" + App.DataDirectory;
        if (_demo) { MessageBox.Show(this, message + "\n\nDemo mode: no data folder is opened.", "About Local Roblox Manager"); return; }
        if (MessageBox.Show(this, message + "\n\nOpen the data folder?", "About Local Roblox Manager", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) == MessageBoxResult.Yes)
        { try { Directory.CreateDirectory(App.DataDirectory); BundledDistribution.ExportDocumentation(); if (BundledDistribution.IsBundled) _ = BesLauncher.Resolve(""); Process.Start(new ProcessStartInfo("explorer.exe", App.DataDirectory) { UseShellExecute = true }); } catch (Exception error) { ShowError(error); } }
    }
    private void ShowError(Exception error)
    { if (_closed) return; StatusMessage = FriendlyErrors.Describe(error); MessageBox.Show(this, StatusMessage, "Local Roblox Manager", MessageBoxButton.OK, MessageBoxImage.Information); }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowExit) { _closed = true; _timer.Stop(); _compatibility.Dispose(); _client.Dispose(); return; }
        e.Cancel = true;
        if (_exiting) return;
        if (_queue is not null && MessageBox.Show(this, "Cancel the launch queue and exit? Roblox clients that have already launched will keep running.", "Exit manager", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        { return; }
        _exiting = true; _queue?.Cancel(); _timer.Stop(); IsEnabled = false;
        _automation.SetPaused(true);
        _windowManager?.Close();
        StatusMessage = "Clearing RAM and BES limits before exiting…";
        try { _fpsLease?.Dispose(); _fpsLease = null; }
        catch (Exception error) { MessageBox.Show(this, FriendlyErrors.Describe(error), "FPS restoration", MessageBoxButton.OK, MessageBoxImage.Information); }
        await _automation.DisposeAsync();
        try { await _resources.DisposeAsync(); }
        catch (Exception error) { MessageBox.Show(this, FriendlyErrors.Describe(error), "Resource cleanup", MessageBoxButton.OK, MessageBoxImage.Information); }
        _allowExit = true; _ = Dispatcher.BeginInvoke(new Action(Close));
    }
}
