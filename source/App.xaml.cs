using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace OutlookAgenda;

public partial class App : Application
{
    private Mutex? _instance;
    private EventWaitHandle? _revealRequested;
    private RegisteredWaitHandle? _revealWait;
    private bool _ownsInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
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
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _revealWait?.Unregister(null);
        if (_ownsInstance)
            _instance!.ReleaseMutex();
        _instance?.Dispose();
        _revealRequested?.Dispose();
        base.OnExit(e);
    }
}
