using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

public sealed class EditAccountWindow : Window
{
    private readonly TextBox _alias;
    private readonly TextBox _group;
    public string Alias => _alias.Text.Trim();
    public string Group => _group.Text.Trim();

    public EditAccountWindow(AccountRecord account)
    {
        Style = (Style)FindResource(typeof(Window));
        Title = "Edit account — @" + account.Username; Width = 440; Height = 355;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(26) };
        panel.Children.Add(new TextBlock { Text = "Account details", FontSize = 23, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "Nickname (optional)", Margin = new Thickness(0, 20, 0, 7) });
        _alias = new TextBox { Text = account.Alias, MaxLength = 60 }; panel.Children.Add(_alias);
        panel.Children.Add(new TextBlock { Text = "Group", Margin = new Thickness(0, 17, 0, 7) });
        _group = new TextBox { Text = account.Group, MaxLength = 40 }; panel.Children.Add(_group);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 23, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
        var save = new Button { Content = "Save details", IsDefault = true, Style = (Style)FindResource("Primary") };
        save.Click += (_, _) => { try { AccountVault.CleanLabel(Alias, 60); AccountVault.CleanLabel(Group, 40); DialogResult = true; } catch (Exception error) { MessageBox.Show(this, FriendlyErrors.Describe(error), "Account details"); } };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons); Content = panel;
    }
}

public sealed class ImportSessionWindow : Window
{
    private readonly PasswordBox _session;
    private readonly TextBlock _status;
    private readonly Button _save;
    private readonly RobloxClient _client;
    private readonly CancellationTokenSource _stop = new();
    public SignedInSession? Result { get; private set; }

    public ImportSessionWindow(RobloxClient client)
    {
        Style = (Style)FindResource(typeof(Window));
        _client = client;
        Title = "Import your session — Local Roblox Manager"; Width = 510; Height = 370;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(26) };
        panel.Children.Add(new TextBlock { Text = "Import a session", FontSize = 23, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "Use only a .ROBLOSECURITY cookie from an account you own. A session gives access to your account: never send it in chat or share it.", TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 12, 0, 20) });
        panel.Children.Add(new TextBlock { Text = "Session cookie (not your password)", Margin = new Thickness(0, 0, 0, 8) });
        _session = new PasswordBox { MaxLength = 16400 }; panel.Children.Add(_session);
        _status = new TextBlock { Text = "Verified directly with Roblox, then encrypted for this Windows account.", TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 12, 0, 10) }; panel.Children.Add(_status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 10, 0) });
        _save = new Button { Content = "Verify & save", IsDefault = true, Style = (Style)FindResource("Primary") }; _save.Click += Save;
        buttons.Children.Add(_save); panel.Children.Add(buttons); Content = panel;
        Closed += (_, _) => { _stop.Cancel(); _session.Clear(); };
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        _save.IsEnabled = false;
        try
        {
            string session = SessionInput.Normalize(_session.Password);
            _session.Clear();
            _status.Text = "Verifying with Roblox…";
            var profile = await _client.GetProfileAsync(session, _stop.Token);
            if (_stop.IsCancellationRequested) return;
            Result = new(profile, session); DialogResult = true;
        }
        catch (Exception error) { if (!_stop.IsCancellationRequested) _status.Text = FriendlyErrors.Describe(error); }
        finally { if (!_stop.IsCancellationRequested) _save.IsEnabled = true; }
    }
}
