using System.ComponentModel;
using System.Windows;
using LocalRobloxManager.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LocalRobloxManager;

public sealed record SignedInSession(RobloxProfile Profile, string Session)
{
    public override string ToString() => "Signed-in session (redacted)";
}

public partial class SignInWindow : Window
{
    private readonly RobloxClient _client;
    private readonly long? _expectedUser;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _profileDirectory = Path.Combine(App.DataDirectory, "SignIn", Guid.NewGuid().ToString("N"));
    private bool _allowClose;
    private bool _cleaning;
    private bool _saving;
    public SignedInSession? Result { get; private set; }

    public SignInWindow(RobloxClient client, long? expectedUser = null)
    {
        InitializeComponent();
        _client = client;
        _expectedUser = expectedUser;
        ContentRendered += InitializeBrowser;
        Closing += CleanUpOnClosing;
    }

    private async void InitializeBrowser(object? sender, EventArgs e)
    {
        try
        {
            Browser.CreationProperties = new CoreWebView2CreationProperties
            { UserDataFolder = _profileDirectory, ProfileName = "SignIn", IsInPrivateModeEnabled = true };
            await Browser.EnsureCoreWebView2Async();
            if (_cleaning || _allowClose) return;
            var core = Browser.CoreWebView2;
            core.Profile.IsPasswordAutosaveEnabled = false;
            core.Profile.IsGeneralAutofillEnabled = false;
            if (!core.Profile.IsInPrivateModeEnabled) throw new UserMessageException("A private sign-in browser could not be created. Update Microsoft Edge WebView2 Runtime and try again.");
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.NavigationStarting += (_, args) =>
            {
                if (!BrowserOrigins.IsRobloxPage(args.Uri))
                { args.Cancel = true; InfoText.Text = "Only HTTPS Roblox pages can open in this sign-in window."; }
            };
            core.SourceChanged += (_, _) =>
            {
                if (Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) OriginText.Text = "Roblox sign-in  ·  " + uri.GetLeftPart(UriPartial.Authority);
            };
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (BrowserOrigins.IsRobloxPage(args.Uri)) core.Navigate(args.Uri);
            };
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.ProcessFailed += (_, _) =>
            { SaveButton.IsEnabled = false; InfoText.Text = "The sign-in browser stopped. Close this window and try again."; };
            // No request-body handlers, DOM scripts, password access, host bridge, or certificate overrides.
            core.Navigate("https://www.roblox.com/login");
            SaveButton.IsEnabled = true;
        }
        catch (Exception error)
        {
            InfoText.Text = error is WebView2RuntimeNotFoundException
                ? "Microsoft Edge WebView2 Runtime is required. Install it from Microsoft, then reopen this window."
                : FriendlyErrors.Describe(error);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _cleaning || Browser.CoreWebView2 is null) return;
        _saving = true;
        SaveButton.IsEnabled = false;
        InfoText.Text = "Checking your signed-in session with Roblox…";
        try
        {
            var cookies = await Browser.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com/");
            var cookie = cookies.FirstOrDefault(c => c.Name == ".ROBLOSECURITY" &&
                (c.Domain.Equals(".roblox.com", StringComparison.OrdinalIgnoreCase) || c.Domain.Equals("roblox.com", StringComparison.OrdinalIgnoreCase) || c.Domain.Equals("www.roblox.com", StringComparison.OrdinalIgnoreCase)));
            if (cookie is null) throw new UserMessageException("Finish signing in to Roblox first, including any verification, then try saving again.");
            string session = SessionInput.Normalize(cookie.Value);
            var profile = await _client.GetProfileAsync(session, _stop.Token);
            if (_cleaning || _stop.IsCancellationRequested) return;
            if (_expectedUser is { } expected && profile.Id != expected)
                throw new UserMessageException("You signed in to a different account. Sign in to the selected account to refresh its session.");
            Result = new(profile, session);
            Close();
        }
        catch (Exception error) { if (!_cleaning) InfoText.Text = FriendlyErrors.Describe(error); }
        finally { _saving = false; if (!_cleaning) SaveButton.IsEnabled = true; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private async void CleanUpOnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        if (_cleaning) return;
        _cleaning = true;
        _stop.Cancel();
        SaveButton.IsEnabled = false;
        InfoText.Text = "Closing the private sign-in session…";
        try
        {
            if (Browser.CoreWebView2 is { } core)
            {
                core.Stop();
                core.CookieManager.DeleteAllCookies();
                var clear = core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
                if (await Task.WhenAny(clear, Task.Delay(3000)) == clear) await clear;
            }
        }
        catch (Exception) { /* InPrivate still prevents persistent password/cookie storage. */ }
        Browser.Dispose();
        await Task.Run(async () =>
        {
            string root = Path.GetFullPath(Path.Combine(App.DataDirectory, "SignIn")) + Path.DirectorySeparatorChar;
            string folder = Path.GetFullPath(_profileDirectory);
            if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) return;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); return; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { await Task.Delay(250); }
            }
        });
        _stop.Dispose();
        _allowClose = true;
        DialogResult = Result is not null;
    }
}
