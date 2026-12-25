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
    private EventWaitHandle? _launcherReady, _launcherStop;
    private DispatcherTimer? _launcherTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        string? lifecycleToken = System.Environment.GetEnvironmentVariable("OFFICE_TOOLS_LIFECYCLE_TOKEN");
        System.Environment.SetEnvironmentVariable("OFFICE_TOOLS_LIFECYCLE_TOKEN", null);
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
        EnableLauncherLifecycle(lifecycleToken, window);
    }

    private void EnableLauncherLifecycle(string? token, MainWindow window)
    {
        if (!System.Guid.TryParseExact(token, "N", out var parsed)) return;
        string prefix = @"Local\OfficeTools.Lifecycle.v1." + parsed.ToString("N");
        try
        {
            _launcherReady = EventWaitHandle.OpenExisting(prefix + ".Ready");
            _launcherStop = EventWaitHandle.OpenExisting(prefix + ".Stop");
            _launcherTimer = new DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(150) };
            _launcherTimer.Tick += (_, _) =>
            {
                if (_launcherStop?.WaitOne(0) != true) return;
                _launcherTimer.Stop();
                window.Close(); // existing save/dispose path, even if hidden
            };
            _launcherTimer.Start();
            _launcherReady.Set();
        }
        catch (System.Exception ex) when (ex is WaitHandleCannotBeOpenedException or System.UnauthorizedAccessException or System.IO.IOException)
        {
            _launcherTimer?.Stop(); _launcherReady?.Dispose(); _launcherStop?.Dispose();
            _launcherReady = _launcherStop = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _launcherTimer?.Stop();
        _launcherReady?.Dispose();
        _launcherStop?.Dispose();
        _revealWait?.Unregister(null);
        if (_ownsInstance)
            _instance!.ReleaseMutex();
        _instance?.Dispose();
        _revealRequested?.Dispose();
        base.OnExit(e);
    }
}
