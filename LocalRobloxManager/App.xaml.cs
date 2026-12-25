using System.Windows;
using System.Security.Principal;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

public partial class App : Application
{
    private Mutex? _single;
    private bool _ownsMutex;
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalRobloxManager");
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool demo = false;
        try
        {
            if (!demo)
            {
                _single = new Mutex(false, "Local\\LocalRobloxManager-" + WindowsIdentity.GetCurrent().User?.Value);
                try { _ownsMutex = _single.WaitOne(0); } catch (AbandonedMutexException) { _ownsMutex = true; }
                if (!_ownsMutex) { MessageBox.Show("Local Roblox Manager is already open for this Windows account.", "Already open"); Shutdown(); return; }
            }
            var window = new MainWindow(demo);
            MainWindow = window;
            window.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show(FriendlyErrors.Describe(error), "Local Roblox Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex) _single?.ReleaseMutex();
        _single?.Dispose();
        base.OnExit(e);
    }
}
