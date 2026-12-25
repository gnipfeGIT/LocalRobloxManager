using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

public sealed class AutomationWindow : Window
{
    private readonly CheckBox _reconnect = new() { Content = "Auto reconnect after a verified network disconnect" }, _exit = new() { Content = "Also restart when this tracked client exits" },
        _afk = new() { Content = "Anti-AFK: camera zoom in, then zoom out" };
    private readonly TextBox _delay = new() { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 3 }, _retries = new() { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 2 },
        _interval = new() { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 2 }, _idle = new() { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 3 };
    private readonly ComboBox _mode = new() { Margin = new(0, 8, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 480 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Khaki };
    public AccountAutomation Settings { get; private set; } = new();
    public AutomationWindow(int count, AccountAutomation initial, bool mixed, bool demo)
    {
        Style = (Style)FindResource(typeof(Window)); Title = "Automation — Local Roblox Manager"; Width = 745; Height = 810; MinWidth = 650; MinHeight = 600;
        MaxHeight = SystemParameters.WorkArea.Height - 30; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new(24) }; root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new()); root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var heading = new StackPanel(); heading.Children.Add(new TextBlock { Text = "Reconnect & camera anti-AFK", FontSize = 25, FontWeight = FontWeights.SemiBold });
        heading.Children.Add(Note(demo ? "DEMO · preview only. No clients or input will be changed." : $"Settings for {count} selected account(s). Both features default to off. Bulk edits skip protected mains; select a main alone to configure it."));
        if (mixed) heading.Children.Add(Note("Selected accounts have different settings. Saving replaces their options with the values below.")); root.Children.Add(heading);
        var body = new StackPanel(); var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 15, 0, 10) }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var reconnect = Section(body, "AUTO RECONNECT");
        _reconnect.IsChecked = initial.AutoReconnect; _exit.IsChecked = initial.RestartOnExit; _exit.Margin = new(19, 12, 0, 0);
        reconnect.Children.Add(_reconnect); reconnect.Children.Add(_exit);
        _delay.Text = initial.ReconnectDelaySeconds.ToString(); _retries.Text = initial.RetryLimit.ToString(); reconnect.Children.Add(Field("First reconnect delay (seconds, 15–600)", _delay)); reconnect.Children.Add(Field("Retry limit (1–20; exponential delay up to 10 minutes)", _retries));
        reconnect.Children.Add(Note("Watches only clients launched and tracked by this manager. Live disconnect detection needs a log file whose process ownership is verified by Windows. Known network failures trigger a delayed restart; other disconnects, intentional leaves and account/security errors pause recovery."));
        reconnect.Children.Add(Note("Reuses the original public/private/follow destination kept in memory. Join success is unverified. When exit recovery is on, closing Roblox's X may restart it if no intentional-leave marker is found. Use the manager's Close clients or Pause automation to stop it. Attempts reset after a verified connection stays stable for 5 minutes, or on a new manual launch."));
        var afk = Section(body, "ANTI-AFK · CAMERA ZOOM"); _afk.IsChecked = initial.AntiAfk; afk.Children.Add(_afk);
        _interval.Text = initial.ZoomIntervalMinutes.ToString(); _idle.Text = initial.IdleSeconds.ToString(); afk.Children.Add(Field("Zoom-pair interval (minutes, 1–15)", _interval));
        _mode.Style = (Style)FindResource("WindowComboBox"); _mode.ItemsSource = new[] { "Brief focus while PC is idle (more reliable)", "Background wheel requests (Roblox may ignore them)" }; _mode.SelectedIndex = (int)initial.ZoomMode; afk.Children.Add(_mode); afk.Children.Add(Field("Minimum PC-idle time before focusing (seconds, 10–600)", _idle));
        afk.Children.Add(Note("Sends one scroll-in step and one scroll-out step, without clicking or jumping. Foreground mode temporarily restores/focuses a minimized client, places the cursor over its viewport, then restores focus, cursor and minimized state if no user activity intervenes. It waits while the PC is in use. Camera limits or game UI may affect the result."));
        afk.Children.Add(Note("Background mode never switches focus, but the client may ignore those messages. A sent/requested zoom pair is not proof that Roblox reset its idle timer. No game injection, hidden input driver or protection bypass is used."));
        var footer = new StackPanel(); Grid.SetRow(footer, 2); root.Children.Add(footer); footer.Children.Add(_error);
        footer.Children.Add(Note("Save & resume re-arms selected tracked accounts, including a paused reconnect. After reopening the manager, launch clients through it again. The sidebar pause button stops new automation actions."));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new(0, 0, 10, 0) });
        var save = new Button { Content = demo ? "Preview settings" : "Save & resume", IsDefault = true, Style = (Style)FindResource("Primary") };
        save.Click += (_, _) =>
        {
            try
            {
                Settings = new() { AutoReconnect = _reconnect.IsChecked == true, RestartOnExit = _exit.IsChecked == true, ReconnectDelaySeconds = Number(_delay.Text), RetryLimit = Number(_retries.Text), AntiAfk = _afk.IsChecked == true, ZoomIntervalMinutes = Number(_interval.Text), IdleSeconds = Number(_idle.Text), ZoomMode = (ZoomInputMode)_mode.SelectedIndex };
                Settings.Validate(); DialogResult = true;
            }
            catch (Exception error) { _error.Text = FriendlyErrors.Describe(error); }
        };
        buttons.Children.Add(save); footer.Children.Add(buttons); Content = root;
    }
    public static string Describe(AccountAutomation settings) => string.Join(" · ", new[] { settings.AutoReconnect ? "Auto reconnect" : "", settings.AntiAfk ? $"Camera zoom every {settings.ZoomIntervalMinutes}m" : "" }.Where(s => s.Length > 0));
    private static int Number(string text) => int.TryParse(text.Trim(), out int number) ? number : throw new UserMessageException("Enter whole numbers for the automation intervals and retry limit.");
    private TextBlock Note(string text) => new() { Text = text, Style = (Style)FindResource("Muted"), FontSize = 12, Margin = new(0, 8, 0, 0) };
    private static FrameworkElement Field(string label, FrameworkElement control)
    { var panel = new StackPanel { Margin = new(19, 11, 0, 3) }; panel.Children.Add(new TextBlock { Text = label, FontSize = 11, Margin = new(0, 0, 0, 5) }); panel.Children.Add(control); return panel; }
    private StackPanel Section(Panel parent, string title)
    {
        var content = new StackPanel(); content.Children.Add(new TextBlock { Text = title, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush"), Margin = new(0, 0, 0, 14) });
        parent.Children.Add(new Border { Background = (Brush)FindResource("PanelBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new(1), CornerRadius = new(8), Padding = new(17), Margin = new(0, 0, 0, 13), Child = content }); return content;
    }
}
