using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace OutlookAgenda;

public partial class App : Application
{
    private Mutex? _instance;
    private EventWaitHandle? _revealRequested;
    private RegisteredWaitHandle? _revealWait;
    private bool _ownsInstance;
    internal LauncherLease Lease { get; set; } = null!;
    private DispatcherTimer? _launcherTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (Lease.StopRequested) { Shutdown(LauncherLease.RequiredExitCode); return; }
        using var user = WindowsIdentity.GetCurrent();
        // Preserve the instance ID during upgrade so the previous version and Office Agenda cannot run side by side.
        string scope = $@"Local\NikaS.OutlookAgenda.{user.User!.Value}";
        _revealRequested = new EventWaitHandle(false, EventResetMode.AutoReset, scope + ".Reveal");
        _instance = new Mutex(false, scope + ".Instance");
        try
        {
            _ownsInstance = _instance.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            _ownsInstance = true;
        }

        if (!_ownsInstance)
        {
            _revealRequested.Set();
            Shutdown();
            return;
        }

        System.Windows.Forms.Application.EnableVisualStyles();
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        _revealWait = ThreadPool.RegisterWaitForSingleObject(_revealRequested,
            (_, _) => Dispatcher.BeginInvoke(window.RevealFromSecondLaunch),
            null, Timeout.Infinite, executeOnlyOnce: false);
        EnableLauncherLifecycle(window);
    }

    private void EnableLauncherLifecycle(MainWindow window)
    {
        _launcherTimer = new DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(150) };
        _launcherTimer.Tick += (_, _) =>
        {
            if (!Lease.StopRequested) return;
            _launcherTimer.Stop();
            window.Close();
        };
        _launcherTimer.Start();
        Lease.SignalReady();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _launcherTimer?.Stop();
        _revealWait?.Unregister(null);
        if (_ownsInstance)
            _instance!.ReleaseMutex();
        _instance?.Dispose();
        _revealRequested?.Dispose();
        base.OnExit(e);
    }
}
