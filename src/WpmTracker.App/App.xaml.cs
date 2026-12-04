using System.Threading;
using System.Windows;

namespace WpmTracker.App;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(true, "Local\\WpmTrackerDesktopApp_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "WPM Tracker is already running (check your Windows system tray).",
                "WPM Tracker",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
