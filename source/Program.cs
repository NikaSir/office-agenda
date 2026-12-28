using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is [OutlookWorker.Argument])
            return OutlookWorker.Run();
        using var lease = LauncherLease.Read();
        if (lease is null)
        {
            Console.Error.WriteLine("Запустите Office Agenda через Office Launcher.");
            return LauncherLease.RequiredExitCode;
        }
        if (args is ["--preview-settings", "panel" or "calendar" or "conference" or "conference-launch" or "alerts", ..])
        {
            AgendaColorMode? colorMode = args switch
            {
                [_, _] or [_, _, "light", ..] => AgendaColorMode.Light,
                [_, _, "dark", ..] => AgendaColorMode.Dark,
                [_, _, "system", ..] => AgendaColorMode.System,
                _ => null
            };
            bool compact = args is [_, "calendar", _, "compact"];
            return colorMode is { } mode && (compact || args.Length <= 3) ? PreviewSettings(args[1], mode, compact, lease) : 2;
        }

        if (args.Length != 0) return 2;
        var app = new App { Lease = lease };
        app.InitializeComponent();
        return app.Run();
    }

    private static int PreviewSettings(string tab, AgendaColorMode colorMode, bool compact, LauncherLease lease)
    {
        Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.ThrowException);
        Forms.Application.EnableVisualStyles();
        var preferences = new AgendaPreferences
        {
            ViewMode = AgendaViewMode.WorkHours,
            ColorMode = colorMode,
            SettingsHeight = compact ? 380 : tab == "conference-launch" ? 560 : 0,
            TrueConfServers = tab == "conference-launch" ? [new("first.example.org", "Организация А", true), new("second.example.org", "Организация Б", false)] : null,
            BackgroundOpacity = 0.8,
            Mode = DockMode.AutoHide,
            MonitorDeviceName = "preview-screen"
        };
        using var dialog = new AgendaSettingsDialog(preferences, [new("preview-screen", "Экран 1 (1920 × 1080)")]);
        dialog.Shown += (_, _) =>
        {
            if (tab == "calendar")
                dialog.SelectCalendarTab();
            else if (tab == "conference")
                dialog.SelectConferenceTab();
            else if (tab == "conference-launch")
                dialog.SelectConferenceLaunchTab();
            else if (tab == "alerts")
                dialog.SelectRemindersTab();
            if (compact)
                dialog.BeginInvoke((Action)ReportPreviewReady);
            else
                ReportPreviewReady();
        };
        using var ownerTimer = new Forms.Timer { Interval = 150 };
        ownerTimer.Tick += (_, _) => { if (lease.StopRequested) dialog.Close(); };
        ownerTimer.Start();
        lease.SignalReady();
        dialog.ShowDialog();
        return 0;

        void ReportPreviewReady()
        {
            if (compact)
            {
                dialog.PerformLayout();
                RevealPreviewTime(dialog);
            }
            Console.WriteLine(dialog.Handle.ToInt64());
            Console.Out.Flush();
        }
    }

    private static void RevealPreviewTime(Forms.Form dialog)
    {
        var editor = Descendants(dialog).OfType<Forms.DateTimePicker>().FirstOrDefault(control =>
            control.Visible && control.AccessibleName == "Конец обеда");
        for (var parent = editor?.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is Forms.ScrollableControl { AutoScroll: true } viewport)
            {
                viewport.ScrollControlIntoView(editor!);
                return;
            }
        }

        static IEnumerable<Forms.Control> Descendants(Forms.Control parent)
        {
            foreach (Forms.Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }
    }
}
