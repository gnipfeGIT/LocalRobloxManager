using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

internal sealed class WindowManagerWindow : Window
{
    private readonly bool _demo;
    private readonly Func<IReadOnlyList<AccountWindowLabel>> _labels;
    private WindowBackend? _backend;
    private readonly Dictionary<WindowTarget, Card> _cards = [];
    private readonly List<WindowTarget> _order = [];
    private List<SavedWindowPlacement> _undo = [];
    private readonly UniformGrid _grid = new() { Columns = 3, Rows = 2 };
    private readonly ComboBox _monitor = new() { MinWidth = 240, Margin = new(0, 0, 8, 8) };
    private readonly ComboBox _layout = new() { Width = 130, Margin = new(0, 0, 8, 8) };
    private readonly ComboBox _columns = new() { Width = 70, Margin = new(7, 0, 8, 0) };
    private readonly TextBlock _summary = new(), _pageText = new(), _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _previous = new() { Content = "Previous", Margin = new(8, 0, 6, 0) }, _next = new() { Content = "Next" }, _undoButton = new() { Content = "Undo arrangement", IsEnabled = false };
    private readonly CheckBox _pause = new() { Content = "Pause previews", Margin = new(14, 0, 0, 0) };
    private readonly CheckBox _compact = new() { Content = "Compact sizing", IsChecked = true, Margin = new(0, 8, 12, 8), ToolTip = "Allow tiles smaller than Roblox's usual drag-resize minimum. Applies to Tile and Cascade; normal dragging keeps Roblox's own minimum." };
    private readonly WrapPanel _actions = new() { Margin = new(0, 15, 0, 0) };
    private readonly CancellationTokenSource _closing = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private int _page;
    private bool _ready, _closed, _layoutQueued;
    internal bool IsArranging { get; private set; }
    private int PageSize => _grid.Columns * 2;

    internal WindowManagerWindow(bool demo, Func<IReadOnlyList<AccountWindowLabel>> labels)
    {
        _demo = demo; _labels = labels; Style = (Style)FindResource(typeof(Window));
        foreach (var combo in new[] { _monitor, _layout, _columns }) combo.Style = (Style)FindResource("WindowComboBox");
        System.Windows.Automation.AutomationProperties.SetName(_monitor, "Target monitor");
        System.Windows.Automation.AutomationProperties.SetName(_layout, "Window arrangement");
        System.Windows.Automation.AutomationProperties.SetName(_columns, "Preview columns");
        Title = "Window manager — Local Roblox Manager"; Width = 1220; Height = 840; MinWidth = 900; MinHeight = 650; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new(22) };
        for (int i = 0; i < 5; i++) root.RowDefinitions.Add(new() { Height = i == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        var header = new DockPanel();
        var refresh = Button("Refresh", (_, _) => { RefreshMonitors(); RefreshClients(); }); DockPanel.SetDock(refresh, Dock.Right); header.Children.Add(refresh);
        var title = new StackPanel(); title.Children.Add(new TextBlock { Text = "Roblox windows", FontSize = 27, FontWeight = FontWeights.SemiBold });
        _summary.Style = (Style)FindResource("Muted"); _summary.Margin = new(0, 5, 0, 0); title.Children.Add(_summary); header.Children.Add(title); root.Children.Add(header);
        var actions = _actions; Grid.SetRow(actions, 1); root.Children.Add(actions);
        actions.Children.Add(_monitor); _layout.ItemsSource = new[] { "Auto grid", "Side by side", "Stacked" }; _layout.SelectedIndex = 0; actions.Children.Add(_layout);
        System.Windows.Automation.AutomationProperties.SetName(_compact, "Compact sizing"); actions.Children.Add(_compact);
        actions.Children.Add(Button("Tile selected", async (_, _) => await ArrangeAsync(false)));
        actions.Children.Add(Button("Cascade selected", async (_, _) => await ArrangeAsync(true)));
        actions.Children.Add(Button("Minimize selected", (_, _) => RunSelected(target => { _backend!.Minimize(target); return "Minimize requests sent."; })));
        _undoButton.Margin = new(0, 0, 8, 8); _undoButton.Click += async (_, _) => await UndoAsync(); actions.Children.Add(_undoButton);
        var view = new DockPanel { Margin = new(0, 2, 0, 7) }; Grid.SetRow(view, 2); root.Children.Add(view);
        var page = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _pageText.VerticalAlignment = VerticalAlignment.Center; page.Children.Add(_pageText); page.Children.Add(_previous); page.Children.Add(_next); DockPanel.SetDock(page, Dock.Right); view.Children.Add(page);
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        options.Children.Add(Button("Select all", (_, _) => { foreach (var card in _cards.Values) card.Selected.IsChecked = true; UpdateCounts(); }, false));
        options.Children.Add(Button("Clear", (_, _) => { foreach (var card in _cards.Values) card.Selected.IsChecked = false; UpdateCounts(); }, false));
        options.Children.Add(new TextBlock { Text = "Columns", VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 0, 0) });
        _columns.ItemsSource = new[] { 2, 3, 4 }; _columns.SelectedItem = 3; _columns.SelectionChanged += (_, _) => { _grid.Columns = (int)_columns.SelectedItem; _page = 0; RebuildPage(); }; options.Children.Add(_columns);
        _pause.Checked += (_, _) => { ReleasePreviews(); QueuePreviewLayout(); }; _pause.Unchecked += (_, _) => QueuePreviewLayout(); options.Children.Add(_pause);
        var top = new CheckBox { Content = "Keep on top", Margin = new(14, 0, 0, 0) }; top.Checked += (_, _) => Topmost = true; top.Unchecked += (_, _) => Topmost = false; options.Children.Add(top);
        view.Children.Add(options);
        Grid.SetRow(_grid, 3); root.Children.Add(_grid);
        var footer = new StackPanel { Margin = new(4, 8, 4, 0) }; Grid.SetRow(footer, 4); root.Children.Add(footer);
        footer.Children.Add(new TextBlock { Text = demo ? "DEMO · Disposable sample windows. Controls affect only those samples; no Roblox or account files are accessed." : "Double-click a preview to open it. Actions include selected cards on every page. Minimized, other-desktop or protected windows may show a frozen or blank preview.", Style = (Style)FindResource("Muted"), FontSize = 11 });
        _message.Foreground = (Brush)FindResource("AccentBrush"); _message.Margin = new(0, 6, 0, 0); footer.Children.Add(_message);
        _previous.Click += (_, _) => { _page--; RebuildPage(); }; _next.Click += (_, _) => { _page++; RebuildPage(); };
        Content = root;
        Loaded += (_, _) =>
        {
            try
            {
                _backend = new RobloxWindowBackend();
                _ready = true; RefreshMonitors(); RefreshClients(); _timer.Start(); Activate();
            }
            catch (Exception error) { _message.Text = FriendlyErrors.Describe(error); }
        };
        _timer.Tick += (_, _) => RefreshClients(); LayoutUpdated += (_, _) => QueuePreviewLayout(); LocationChanged += (_, _) => QueuePreviewLayout();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) ReleasePreviews(); else QueuePreviewLayout(); };
        Closed += (_, _) => { _closed = true; _closing.Cancel(); _timer.Stop(); ReleasePreviews(); _backend?.Dispose(); };
    }

    private Button Button(string label, RoutedEventHandler action, bool bottomMargin = true)
    {
        var button = new Button { Content = label, Padding = new(11, 8, 11, 8), Margin = new(0, 0, 7, bottomMargin ? 8 : 0) }; button.Click += action; return button;
    }
    private void RefreshMonitors()
    {
        string? selected = (_monitor.SelectedItem as DisplayMonitor)?.Device;
        var displays = DisplayMonitor.Discover(); _monitor.ItemsSource = displays;
        _monitor.SelectedItem = displays.FirstOrDefault(d => d.Device == selected) ?? displays.FirstOrDefault(d => d.Label.Contains("primary")) ?? displays.FirstOrDefault();
    }
    private void RefreshClients()
    {
        if (!_ready || _closed || WindowState == WindowState.Minimized) return;
        try
        {
            var clients = _backend!.Discover(); var labels = _demo ? [] : _labels(); bool changed = false;
            foreach (var target in _order.Where(key => clients.All(c => c.Target != key)).ToArray())
            { _cards[target].Dispose(); _cards.Remove(target); _order.Remove(target); changed = true; }
            foreach (var client in clients)
            {
                if (!_cards.TryGetValue(client.Target, out var card))
                {
                    card = new Card(this, client.Target); _cards.Add(client.Target, card); _order.Add(client.Target); changed = true;
                }
                var label = labels.FirstOrDefault(a => a.Identity == client.Target.Identity);
                card.Name.Text = client.DemoName ?? label?.Name ?? "Roblox · PID " + client.Target.Identity.ProcessId;
                card.Name.ToolTip = card.Name.Text;
                card.Subtitle.Text = _demo ? "Disposable sample client" : label is null ? "Account unknown · PID " + client.Target.Identity.ProcessId : label.Username + " · " + label.Group + (label.Main ? " · MAIN" : "");
                card.Metrics.Text = _demo ? "Demo windows share the manager process" : $"Private RAM {client.PrivateMb?.ToString("0.0") ?? "—"} MB  ·  CPU {client.Cpu}  ·  {(int)client.Uptime.TotalHours:00}:{client.Uptime.Minutes:00}:{client.Uptime.Seconds:00}";
                card.Metrics.ToolTip = $"PID {client.Target.Identity.ProcessId}\nTotal working set {client.WorkingSetMb:0.0} MB\nCPU is a sampled percentage of the whole CPU.\nUptime is the process age.";
                card.Status.Text = client.Minimized ? "Minimized · preview may be paused" : client.OtherDesktop ? "Other desktop · preview may be unavailable" : "Window open";
            }
            if (changed) RebuildPage(); else { UpdateCounts(); QueuePreviewLayout(); }
        }
        catch (Exception error) { _message.Text = FriendlyErrors.Describe(error); }
    }
    private void RebuildPage()
    {
        ReleasePreviews(); _grid.Children.Clear(); _page = Math.Clamp(_page, 0, Math.Max(0, (_order.Count - 1) / PageSize));
        foreach (var target in _order.Skip(_page * PageSize).Take(PageSize)) _grid.Children.Add(_cards[target].Root);
        if (_order.Count == 0) _grid.Children.Add(new TextBlock { Text = "No Roblox windows found\nLaunch clients from the manager or Roblox, then refresh.", Style = (Style)FindResource("Muted"), FontSize = 17, Margin = new(20), VerticalAlignment = VerticalAlignment.Center });
        UpdateCounts(); QueuePreviewLayout();
    }
    private void UpdateCounts()
    {
        int selected = _cards.Values.Count(c => c.Selected.IsChecked == true);
        _summary.Text = $"{_cards.Count} window(s) · {selected} selected · updates every 2 seconds";
        int pages = Math.Max(1, (_order.Count + PageSize - 1) / PageSize);
        _pageText.Text = $"Page {_page + 1} / {pages}"; _previous.IsEnabled = _page > 0; _next.IsEnabled = _page + 1 < pages;
        _undoButton.IsEnabled = _undo.Count != 0;
    }
    private void QueuePreviewLayout()
    {
        if (!_ready || _closed || _layoutQueued) return;
        _layoutQueued = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _layoutQueued = false;
            if (_closed) return;
            foreach (var target in _order.Skip(_page * PageSize).Take(PageSize))
            {
                var card = _cards[target];
                if (_pause.IsChecked == true || WindowState == WindowState.Minimized) { card.Release(); card.Placeholder.Text = "Previews paused"; continue; }
                try
                {
                    card.Thumbnail ??= new LiveThumbnail(this, target, _backend!);
                    card.Thumbnail.Update(this, card.Preview, card.Preview.IsVisible && card.Preview.ActualWidth >= 1 && card.Preview.ActualHeight >= 1);
                }
                catch (Exception error) { card.Release(); card.Placeholder.Text = FriendlyErrors.Describe(error); }
            }
        }));
    }
    private void ReleasePreviews() { foreach (var card in _cards.Values) card.Release(); }
    private WindowTarget[] Selected() => _order.Where(key => _cards[key].Selected.IsChecked == true).ToArray();
    private void Show(WindowTarget target)
    {
        try { _message.Text = _backend!.Show(target) ? "Client brought to the front." : "Client restored. Windows blocked foreground focus; select it on the taskbar."; }
        catch (Exception error) { _message.Text = FriendlyErrors.Describe(error); }
    }
    private void RunSelected(Func<WindowTarget, string> action)
    {
        if (IsArranging) return;
        var selected = Selected(); if (selected.Length == 0) { _message.Text = "Select at least one window."; return; }
        int success = 0; string message = "", failure = "";
        foreach (var target in selected) try { message = action(target); success++; } catch (Exception error) { failure = FriendlyErrors.Describe(error); }
        _message.Text = $"{success} of {selected.Length} window(s): {message}" + (failure.Length == 0 ? "" : " " + failure);
    }
    private async Task ArrangeAsync(bool cascade)
    {
        if (IsArranging || _closed) return;
        var selected = Selected(); if (selected.Length == 0) { _message.Text = "Select at least one window."; return; }
        IsArranging = true; _actions.IsEnabled = false; _grid.IsEnabled = false; _timer.Stop();
        _message.Text = $"Arranging and checking {selected.Length} windows…";
        try
        {
            string? device = (_monitor.SelectedItem as DisplayMonitor)?.Device;
            var monitor = DisplayMonitor.Discover().FirstOrDefault(d => d.Device == device) ?? throw new UserMessageException("The chosen monitor is unavailable. Refresh and choose a monitor.");
            var rectangles = cascade ? WindowLayouts.Cascade(monitor.WorkArea, selected.Length) : WindowLayouts.Tile(monitor.WorkArea, selected.Length, (WindowLayout)_layout.SelectedIndex);
            _undo = await _backend!.ArrangeAsync(selected, rectangles, _compact.IsChecked == true, _closing.Token);
            _message.Text = $"{selected.Length} windows arranged and bounds verified. Smallest tile: {rectangles.Min(r => r.Width)} × {rectangles.Min(r => r.Height)} px. Undo restores the previous layout.";
            UpdateCounts();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { _message.Text = FriendlyErrors.Describe(error); }
        finally
        {
            IsArranging = false;
            if (!_closed) { _actions.IsEnabled = true; _grid.IsEnabled = true; _timer.Start(); }
        }
    }
    private async Task UndoAsync()
    {
        if (IsArranging) return;
        IsArranging = true; _actions.IsEnabled = false; _grid.IsEnabled = false; _timer.Stop();
        int restored = 0; string failure = "";
        try
        {
            await Task.WhenAll(_undo.Select(async saved =>
            {
                try { await _backend!.RestoreAsync(saved, _closing.Token); restored++; }
                catch (Exception error) { failure = FriendlyErrors.Describe(error); }
            }));
            _message.Text = $"Previous placements restored for {restored} window(s)." + (failure.Length == 0 ? "" : " " + failure);
            _undo.Clear(); UpdateCounts();
        }
        finally
        {
            IsArranging = false;
            if (!_closed) { _actions.IsEnabled = true; _grid.IsEnabled = true; _timer.Start(); }
        }
    }
    private void Reorder(WindowTarget target, int offset)
    {
        int index = _order.IndexOf(target), destination = index + offset;
        if (index < 0 || destination < 0 || destination >= _order.Count) return;
        (_order[index], _order[destination]) = (_order[destination], _order[index]); RebuildPage();
    }

    private sealed class Card : IDisposable
    {
        public readonly Border Root, Preview;
        public readonly CheckBox Selected = new() { IsChecked = true, Margin = new(0, 0, 8, 0) };
        public readonly TextBlock Name = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, Subtitle = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis },
            Metrics = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap }, Status = new() { FontSize = 11 }, Placeholder = new() { Text = "Live preview\nDouble-click to show", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(12) };
        public LiveThumbnail? Thumbnail;
        public Card(WindowManagerWindow owner, WindowTarget target)
        {
            Root = new Border { Background = (Brush)owner.FindResource("PanelBrush"), BorderBrush = (Brush)owner.FindResource("LineBrush"), BorderThickness = new(1), CornerRadius = new(9), Padding = new(12), Margin = new(5) };
            var grid = new Grid(); for (int i = 0; i < 5; i++) grid.RowDefinitions.Add(new() { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto }); Root.Child = grid;
            var header = new DockPanel(); Selected.ToolTip = "Include this client in window actions"; Selected.Checked += (_, _) => owner.UpdateCounts(); Selected.Unchecked += (_, _) => owner.UpdateCounts(); DockPanel.SetDock(Selected, Dock.Left); header.Children.Add(Selected);
            var arrows = new StackPanel { Orientation = Orientation.Horizontal };
            var left = owner.Button("‹", (_, _) => owner.Reorder(target, -1), false); left.Padding = new(7, 2, 7, 2); left.ToolTip = "Move this card earlier";
            var right = owner.Button("›", (_, _) => owner.Reorder(target, 1), false); right.Padding = new(7, 2, 7, 2); right.ToolTip = "Move this card later";
            arrows.Children.Add(left); arrows.Children.Add(right); DockPanel.SetDock(arrows, Dock.Right); header.Children.Add(arrows); header.Children.Add(Name); grid.Children.Add(header);
            Subtitle.Foreground = (Brush)owner.FindResource("MutedBrush"); Subtitle.Margin = new(0, 5, 0, 0); Grid.SetRow(Subtitle, 1); grid.Children.Add(Subtitle);
            Placeholder.Foreground = (Brush)owner.FindResource("MutedBrush");
            Preview = new Border { Background = new SolidColorBrush(Color.FromRgb(10, 14, 19)), Margin = new(0, 10, 0, 10), Child = Placeholder, Cursor = Cursors.Hand };
            Preview.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) owner.Show(target); }; Grid.SetRow(Preview, 2); grid.Children.Add(Preview);
            Metrics.Foreground = (Brush)owner.FindResource("MutedBrush"); Grid.SetRow(Metrics, 3); grid.Children.Add(Metrics);
            var footer = new DockPanel { Margin = new(0, 8, 0, 0) }; Grid.SetRow(footer, 4); grid.Children.Add(footer);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal }; var show = owner.Button("Show", (_, _) => owner.Show(target), false); show.Padding = new(9, 5, 9, 5);
            var minimize = owner.Button("Minimize", (_, _) => { try { owner._backend!.Minimize(target); owner._message.Text = "Minimize request sent."; } catch (Exception error) { owner._message.Text = FriendlyErrors.Describe(error); } }, false); minimize.Padding = new(9, 5, 9, 5);
            buttons.Children.Add(show); buttons.Children.Add(minimize); DockPanel.SetDock(buttons, Dock.Right); footer.Children.Add(buttons); Status.Foreground = (Brush)owner.FindResource("AccentBrush"); Status.VerticalAlignment = VerticalAlignment.Center; Status.TextWrapping = TextWrapping.Wrap; footer.Children.Add(Status);
        }
        public void Release() { Thumbnail?.Dispose(); Thumbnail = null; }
        public void Dispose() => Release();
    }
}
