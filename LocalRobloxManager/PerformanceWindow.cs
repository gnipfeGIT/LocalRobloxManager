using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LocalRobloxManager.Core;
using Microsoft.Win32;

namespace LocalRobloxManager;

public sealed class PerformanceWindow : Window
{
    private readonly CheckBox _fpsEnabled = new() { Content = "Use FPS launch target for selected accounts (experimental)" };
    private readonly CheckBox _main = new() { Content = "Protected main — no RAM / CPU limits; skip bulk edits" };
    private readonly TextBox _fps = new() { MaxLength = 4, Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _apply = new();
    private readonly CheckBox _ramEnabled = new() { Content = "Cap resident RAM (working set)" };
    private readonly TextBox _ram = new() { MaxLength = 6, Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _cpuEnabled = new() { Content = "Reduce CPU time using BES" };
    private readonly TextBox _cpu = new() { MaxLength = 2, Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _bes = new() { IsReadOnly = true };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(243, 205, 128)) };
    private readonly bool _demo;
    private string _besPath;
    public bool ApplyToSelected => _apply.IsChecked == true;
    public ClientTuning Tuning { get; private set; } = new();
    public string BesPath => _besPath;
    public bool RestoreFps { get; private set; }

    public PerformanceWindow(int selectedCount, ClientTuning initial, bool mixed, PerformanceDocument document, int? currentFps, bool canRestore, bool demo)
    {
        _demo = demo; _besPath = document.BesExecutable;
        Style = (Style)FindResource(typeof(Window));
        Title = "Performance — Local Roblox Manager"; Width = 730; Height = 820;
        MinWidth = 640; MinHeight = 620; MaxHeight = SystemParameters.WorkArea.Height - 30;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new()); root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var heading = new StackPanel(); heading.Children.Add(new TextBlock { Text = "Performance controls", FontSize = 25, FontWeight = FontWeights.SemiBold });
        heading.Children.Add(Note(demo ? "DEMO — settings can be previewed; no files or processes are changed." : "Options are saved per account. Select your main alone to protect it before editing alts.")); root.Children.Add(heading);
        var body = new StackPanel { Margin = new Thickness(0, 15, 0, 8) };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var fpsPanel = Section(body, "FPS · SELECTED ACCOUNTS · NEXT LAUNCH");
        _fpsEnabled.IsChecked = initial.FpsCap is not null;
        _fpsEnabled.IsEnabled = selectedCount > 0;
        _fps.Text = (initial.FpsCap ?? 30).ToString(System.Globalization.CultureInfo.InvariantCulture);
        fpsPanel.Children.Add(_fpsEnabled); fpsPanel.Children.Add(Field("Target FPS (5–1000)", _fps));
        fpsPanel.Children.Add(Note("Stages this account's FPS in Roblox's native shared file while it starts, then restores the previous value. Running clients are not patched. Roblox may ignore or share this value; independent live FPS limits are not verified. Check each client's FPS in Roblox."));
        fpsPanel.Children.Add(Note($"Leave disabled for your main's normal Roblox setting (currently {currentFps?.ToString() ?? "default"}). The old global FPS preference is no longer applied automatically. Restore below can undo the 0.2 global edit after closing Roblox."));
        var restore = new Button { Content = "Restore pre-manager FPS", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 9, 0, 0), IsEnabled = canRestore && !demo };
        restore.Click += (_, _) => { RestoreFps = true; DialogResult = true; }; fpsPanel.Children.Add(restore);

        var selectedPanel = Section(body, "ACCOUNT PROFILE · RAM & CPU");
        _main.IsEnabled = selectedCount == 1; _main.IsChecked = selectedCount == 1 && initial.ProtectedMain;
        selectedPanel.Children.Add(_main);
        _apply.Content = selectedCount == 0 ? "Select accounts in the main window to configure performance" : $"Replace options for {selectedCount} selected account(s); skip protected mains in bulk";
        _apply.IsChecked = selectedCount > 0; _apply.IsEnabled = selectedCount > 0; selectedPanel.Children.Add(_apply);
        if (mixed) selectedPanel.Children.Add(Note("These accounts have different settings. Values come from the first account. Saving replaces selected profiles except protected mains in bulk selections."));
        var controls = new StackPanel { Margin = new Thickness(0, 14, 0, 0), IsEnabled = selectedCount > 0 };
        _apply.Checked += (_, _) => controls.IsEnabled = true; _apply.Unchecked += (_, _) => controls.IsEnabled = false;
        _ramEnabled.IsChecked = initial.MemoryCapMb != 0; _ram.Text = (initial.MemoryCapMb == 0 ? 512 : initial.MemoryCapMb).ToString(System.Globalization.CultureInfo.InvariantCulture);
        controls.Children.Add(_ramEnabled); controls.Children.Add(Field("Maximum resident RAM per client (MB)", _ram));
        controls.Children.Add(Note("128–131072 MB of total working set, including shared pages. Checked every 2 seconds and reapplied if changed. The row reports verified policy or failure, not a guaranteed Task Manager number. A low cap can cause paging or stutter. Private commit and VRAM are not capped."));
        _cpuEnabled.IsChecked = initial.CpuReductionPercent != 0; _cpu.Text = (initial.CpuReductionPercent == 0 ? 10 : initial.CpuReductionPercent).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _cpuEnabled.Margin = new Thickness(0, 15, 0, 0);
        controls.Children.Add(_cpuEnabled); controls.Children.Add(Field("CPU time reduction per client (%)", _cpu));
        void ProtectMain() { if (_main.IsChecked == true) { _ramEnabled.IsChecked = false; _cpuEnabled.IsChecked = false; } _ramEnabled.IsEnabled = _cpuEnabled.IsEnabled = _main.IsChecked != true; }
        _main.Checked += (_, _) => ProtectMain(); _main.Unchecked += (_, _) => ProtectMain(); ProtectMain();
        controls.Children.Add(Note("BES removes 1–95% of the client's available CPU time; this is not a total-system CPU percentage cap. New launches get a 10-second startup grace. Windows or Roblox may refuse throttling."));
        selectedPanel.Children.Add(controls);

        var besPanel = Section(body, "BES TOOL");
        UpdateBesText(); besPanel.Children.Add(_bes);
        var tools = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var bundled = new Button { Content = "Use default BES path", Margin = new Thickness(0, 0, 8, 0) };
        bundled.Click += (_, _) => { _besPath = ""; UpdateBesText(); };
        var browse = new Button { Content = "Choose BES.exe…", IsEnabled = !demo, Margin = new Thickness(0, 0, 8, 0) };
        browse.Click += (_, _) =>
        {
            var file = new OpenFileDialog { Filter = "BES executable|BES.exe", Title = "Choose your BES executable", CheckFileExists = true };
            if (file.ShowDialog(this) == true) { _besPath = file.FileName; UpdateBesText(); }
        };
        var open = new Button { Content = "Open BES", IsEnabled = !demo };
        open.Click += (_, _) => { try { BesLauncher.OpenInterface(_besPath); } catch (Exception error) { _error.Text = FriendlyErrors.Describe(error); } };
        tools.Children.Add(bundled); tools.Children.Add(browse); tools.Children.Add(open); besPanel.Children.Add(tools);
        besPanel.Children.Add(Note("BES is optional and supplied separately in this source-only repository. Choose your BES.exe to enable CPU reduction. PID-specific requests are labelled as requested; check BES to confirm throttling. Other BES targets are left alone."));
        var footer = new StackPanel(); Grid.SetRow(footer, 2); root.Children.Add(footer); footer.Children.Add(_error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 10, 0) });
        var save = new Button { Content = demo ? "Preview settings" : "Save & apply", IsDefault = true, Style = (Style)FindResource("Primary") }; save.Click += Save;
        buttons.Children.Add(save); footer.Children.Add(buttons); Content = root;
        _fpsEnabled.Checked += (_, _) => _fps.IsEnabled = true; _fpsEnabled.Unchecked += (_, _) => _fps.IsEnabled = false; _fps.IsEnabled = _fpsEnabled.IsChecked == true;
    }
    private void Save(object sender, RoutedEventArgs e)
    {
        try
        {
            Tuning = new ClientTuning
            {
                FpsCap = ApplyToSelected && _fpsEnabled.IsChecked == true ? Number(_fps.Text, "FPS") : null,
                ProtectedMain = _main.IsChecked == true,
                MemoryCapMb = ApplyToSelected && _ramEnabled.IsChecked == true ? Number(_ram.Text, "RAM") : 0,
                CpuReductionPercent = ApplyToSelected && _cpuEnabled.IsChecked == true ? Number(_cpu.Text, "CPU reduction") : 0
            };
            Tuning.Validate();
            if (ApplyToSelected && _ramEnabled.IsChecked == true && Tuning.MemoryCapMb == 0 || ApplyToSelected && _cpuEnabled.IsChecked == true && Tuning.CpuReductionPercent == 0)
                throw new UserMessageException("Enter a positive value, or turn the corresponding control off.");
            if (Tuning.CpuReductionPercent != 0 && !_demo) BesLauncher.Resolve(_besPath);
            DialogResult = true;
        }
        catch (Exception error) { _error.Text = FriendlyErrors.Describe(error); }
    }
    private static int Number(string text, string label) => int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value)
        ? value : throw new UserMessageException("Enter a whole number for " + label + ".");
    private void UpdateBesText() => _bes.Text = string.IsNullOrEmpty(_besPath) ? "Default: Tools/BES/BES.exe (supplied separately)" : _besPath;
    private TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
    private static FrameworkElement Field(string label, FrameworkElement control)
    {
        var panel = new StackPanel { Margin = new Thickness(19, 9, 0, 6) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 11, Margin = new Thickness(0, 0, 0, 6) }); panel.Children.Add(control); return panel;
    }
    private StackPanel Section(Panel body, string title)
    {
        var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = title, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush"), Margin = new Thickness(0, 0, 0, 13) });
        body.Children.Add(new Border { Background = (Brush)FindResource("PanelBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(17), Margin = new Thickness(0, 0, 0, 13), Child = panel }); return panel;
    }
}
