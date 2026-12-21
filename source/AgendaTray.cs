using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed class AgendaTray : IDisposable
{
    private const string ApplicationName = "Office Agenda";
    private const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly Dispatcher _dispatcher;
    private readonly Func<(DateTime? CompleteReadAt, bool HasData, string? Message, string? Details)> _getCalendarInfo;
    private readonly Action _showSettings;
    private readonly Action _showPanel;
    private readonly Action _refresh;
    private readonly Action _exit;
    private Icon _icon;
    private (Size Size, Color Foreground, bool HighContrast) _iconAppearance;
    private TrayMeetingStatus _meetingStatus;
    private (CalendarDay? Day, CalendarDay? NextDay, DateTime LocalDay, DateTime CheckedUtc, DateTime NextCheckUtc) _meetingCheck;
    private readonly Font _menuFont;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.NotifyIcon _notifyIcon;
    private bool _disposed;

    public AgendaTray(
        Dispatcher dispatcher,
        Func<(DateTime? CompleteReadAt, bool HasData, string? Message, string? Details)> getCalendarInfo,
        Action showSettings,
        Action showPanel,
        Action refresh,
        Action exit)
    {
        _dispatcher = dispatcher;
        _dispatcher.VerifyAccess();
        _getCalendarInfo = getCalendarInfo;
        _showSettings = showSettings;
        _showPanel = showPanel;
        _refresh = refresh;
        _exit = exit;

        _iconAppearance = GetIconAppearance();
        _icon = TrayCalendarIcon.Create(_iconAppearance.Size, _iconAppearance.Foreground, _meetingStatus,
            _iconAppearance.HighContrast);
        _menuFont = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        _menu = new Forms.ContextMenuStrip { Font = _menuFont };
        _menu.Opening += OnMenuOpening;

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = IconTooltip(_meetingStatus),
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.MouseDoubleClick += OnIconDoubleClick;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _dispatcher.VerifyAccess();
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _menuFont.Dispose();
        _icon.Dispose();
    }

    private static (Size Size, Color Foreground, bool HighContrast) GetIconAppearance()
    {
        bool highContrast = Forms.SystemInformation.HighContrast;
        var foreground = highContrast ? SystemColors.WindowText
            : Registry.GetValue(ThemeKey, "SystemUsesLightTheme", 0) is 1 ? Color.Black : Color.White;
        return (Forms.SystemInformation.SmallIconSize, foreground, highContrast);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => Dispatch(UpdateIcon);

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatch(UpdateIcon);

    internal void UpdateMeetingStatus(CalendarDay? day, CalendarDay? nextDay, DateTime now)
    {
        var utc = now.ToUniversalTime();
        var localDay = now.Date;
        if (ReferenceEquals(day, _meetingCheck.Day) && ReferenceEquals(nextDay, _meetingCheck.NextDay) &&
            localDay == _meetingCheck.LocalDay && utc >= _meetingCheck.CheckedUtc && utc < _meetingCheck.NextCheckUtc)
        {
            return;
        }

        var dayEndUtc = AgendaLayout.DayBoundsUtc(localDay).End;
        var (status, nextCheckUtc) = TrayMeetingAvailability.Evaluate(day, utc, nextDay, dayEndUtc);
        _meetingCheck = (day, nextDay, localDay, utc, nextCheckUtc);
        ReplaceIconIfChanged(_iconAppearance, status);
    }

    private void UpdateIcon() => ReplaceIconIfChanged(GetIconAppearance(), _meetingStatus);

    private void ReplaceIconIfChanged((Size Size, Color Foreground, bool HighContrast) appearance, TrayMeetingStatus status)
    {
        if (appearance == _iconAppearance && status == _meetingStatus)
            return;

        var next = TrayCalendarIcon.Create(appearance.Size, appearance.Foreground, status, appearance.HighContrast);
        try
        {
            _notifyIcon.Icon = next;
        }
        catch
        {
            next.Dispose();
            throw;
        }

        _icon.Dispose();
        _icon = next;
        _iconAppearance = appearance;
        _meetingStatus = status;
        _notifyIcon.Text = IconTooltip(status);
    }

    private static string IconTooltip(TrayMeetingStatus status) => status switch
    {
        TrayMeetingStatus.Busy => $"{ApplicationName} — Идёт встреча",
        TrayMeetingStatus.Upcoming => $"{ApplicationName} — Встреча в ближайшие 15 минут",
        TrayMeetingStatus.Free => $"{ApplicationName} — Сейчас свободно",
        _ => $"{ApplicationName} — Статус календаря недоступен"
    };

    private void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        while (_menu.Items.Count > 0)
        {
            Forms.ToolStripItem oldItem = _menu.Items[0];
            _menu.Items.RemoveAt(0);
            oldItem.Dispose();
        }

        var (completeReadAt, hasData, message, details) = _getCalendarInfo();
        if (message is not null)
        {
            _menu.Items.Add(Information(message, details));
        }

        _menu.Items.AddRange(
        [
            Command("Показать расписание", _showPanel),
            Command("Обновить сейчас", _refresh),
            new Forms.ToolStripSeparator(),
            Command("Настройки…", _showSettings),
            new Forms.ToolStripSeparator(),
            Information(completeReadAt is { } time
                ? $"Полные данные от {MainWindow.FormatCalendarReadTime(time)}"
                : hasData ? "Есть дни без полного обновления" : "Календарь ещё не обновлялся"),
            Command("Выход", _exit)
        ]);
        e.Cancel = false;
    }

    private Forms.ToolStripMenuItem Command(string title, Action action)
    {
        var command = MenuItem(title);
        command.Click += (_, _) => Dispatch(action);
        return command;
    }

    private Forms.ToolStripMenuItem Information(string title, string? details = null)
    {
        var item = MenuItem(title);
        item.Enabled = false;
        item.AutoToolTip = false;
        item.ToolTipText = details;
        return item;
    }

    private Forms.ToolStripMenuItem MenuItem(string title) => new(title) { Font = _menuFont };

    private void OnIconDoubleClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            Dispatch(_showPanel);
        }
    }

    private void Dispatch(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted)
        {
            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (!_disposed)
            {
                action();
            }
        });
    }
}
