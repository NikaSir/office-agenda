using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dark = OutlookAgenda.AgendaCalendarDarkPalette;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

public partial class MainWindow : Window
{
    internal static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan OutlookDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CalendarDataMaximumAge = RefreshInterval + OutlookDelay + TimeSpan.FromSeconds(5);
    private static readonly Brush ClassicBorder = AgendaDayView.Color(0xFF9DB5C8);
    private static readonly Brush ClassicInk = AgendaDayView.Color(0xFF192F40);
    private static readonly Brush ClassicGrip = AgendaDayView.Color(0xFF6F899E);
    private static readonly Brush ClassicActiveGrip = AgendaDayView.Color(0xFF176997);
    private static readonly Brush ClassicWarning = AgendaDayView.Color(0xECF6FAFD);
    private static readonly Brush NikaSWarningSurface = AgendaDayView.Color(0xFFFFF3D0);
    private static readonly Brush NikaSWarningBorder = AgendaDayView.Color(0xFFE9CB81);
    private static readonly Brush DarkWarningSurface = AgendaDayView.Color(0xFF392F22);
    private static readonly Brush DarkWarningBorder = AgendaDayView.Color(0xFF896839);
    private static readonly Brush DarkWarningInk = AgendaDayView.Color(0xFFFFDB9D);
    private static readonly Brush LightWarningInk = AgendaDayView.Color(0xFF864500);

    private readonly AgendaPreferences _preferences;
    private readonly OutlookWorkerClient _outlook;
    private readonly EdgeDockController _dock;
    private readonly AgendaTray _tray;
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer _saveTimer;
    private readonly Dictionary<DateTime, DayPanel> _days = [];
    private readonly Dictionary<DateTime, (double Scroll, CalendarAppointment? Selection, double? AllDayScroll)>
        _dayPositions = [];
    private CalendarRange _visibleRange;
    private CalendarSnapshot? _snapshot;
    private Task? _activeRead;
    private AgendaSettingsDialog? _settingsDialog;
    private string? _calendarFailure;
    private (string? Message, string? Details) _status = ("Подключение к Outlook…", null);
    private DateTime _lastPaintedUtc;
    private DateTime _nextMeetingTransitionUtc;
    private TimeZoneInfo _localTimeZone = TimeZoneInfo.Local;
    private int _calendarReadVersion;
    private bool _systemSettingsQueued;
    private long _lastRefreshFinished;
    private int _visibleColumns;
    private int _visibleRows;
    private AgendaViewMode _visibleViewMode;
    private AgendaAppearance _visibleAppearance;
    private bool _visibleDark;
    private bool _isDark;
    private bool _highContrast;
    private (Color Window, Color WindowText, Color Control, Color ControlText, Color Highlight, Color HighlightText)?
        _visibleContrastColors;
    private AgendaWorkHours? _visibleWorkHours;
    private AgendaLunchBreak _visibleLunchBreak;
    private bool _ready;
    private bool _closed;
    private bool _opening;
    private bool _refreshRequested;
    private bool _readIsSlow;
    private bool _dirty;
    private double _resizeStartX;
    private double _resizeStartY;
    private double _resizeStartWidth;
    private double _resizeStartHeight;
    private double _resizeDpi;

    public MainWindow()
    {
        InitializeComponent();

        _preferences = AgendaPreferences.Load();
        _visibleRange = new CalendarRange(DateTime.Today, 0);
        Width = _preferences.Width;
        Height = _preferences.Height;
        ApplyCalendarScale();
        UpdateResizeSide();

        _outlook = new OutlookWorkerClient();
        _dock = new EdgeDockController(this, PanelSurface);
        ApplyAppearance();
        _dock.SystemSettingsChanged += OnSystemSettingsChanged;
        _dock.SelectMonitor(_preferences.MonitorDeviceName);
        _dock.Apply(_preferences.Side, _preferences.Mode);
        _tray = new AgendaTray(Dispatcher,
            () => (_snapshot?.OldestCompleteReadIn(_visibleRange), _snapshot?.HasDataIn(_visibleRange) == true,
                _status.Message, _status.Details),
            ShowSettings, _dock.Reveal, () => _ = RefreshAsync(manual: true), Close);
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += OnClockTick;
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _saveTimer.Tick += (_, _) => SavePreferences();

        _ready = true;
        Loaded += OnLoaded;
        IsVisibleChanged += OnVisibilityChanged;
        Closing += (_, _) => SavePreferences();
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        LayoutDays();
        PaintTime(DateTime.Now);
        _clock.Start();
        await RefreshAsync(manual: false);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        CloseMeetingReminders();
        _settingsDialog?.Close();
        _clock.Stop();
        _saveTimer.Stop();
        _tray.Dispose();
        _dock.SystemSettingsChanged -= OnSystemSettingsChanged;
        _dock.Dispose();
        _outlook.Dispose();
    }

    internal void RevealFromSecondLaunch()
    {
        if (!_closed)
            _dock.Reveal();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _clock.IsEnabled)
        {
            _lastPaintedUtc = default;
            PaintTime(DateTime.Now);
        }
    }

    private void OnSystemSettingsChanged(object? sender, EventArgs e)
    {
        if (_closed || _systemSettingsQueued)
            return;

        _systemSettingsQueued = true;
        Dispatcher.BeginInvoke(new Action(ApplySystemSettings), DispatcherPriority.Background);
    }

    private void ApplySystemSettings()
    {
        _systemSettingsQueued = false;
        if (_closed)
            return;

        _settingsDialog?.RefreshSystemAppearance();
        bool highContrast = SystemParameters.HighContrast;
        if (highContrast != _highContrast || (highContrast
            ? _visibleContrastColors != ReadContrastColors()
            : AgendaTheme.IsDark(_preferences.ColorMode) != _isDark))
        {
            ApplyAppearance();
            LayoutDays();
        }

        TimeZoneInfo.ClearCachedData();
        var localTimeZone = TimeZoneInfo.Local;
        if (!_localTimeZone.Equals(localTimeZone))
        {
            _localTimeZone = localTimeZone;
            _calendarReadVersion++;
            _snapshot = null;
            _calendarFailure = null;
            _readIsSlow = false;
            _refreshRequested = true;
            LayoutDays(scrollToNow: true, rebuild: true);
            _ = RefreshAsync(manual: false);
        }

        var now = DateTime.Now;
        if (_visibleRange.Start != now.Date)
            LayoutDays(scrollToNow: true);
        UpdateTrayTime(now);
        RefreshMeetingReminderPlacement();
        _lastPaintedUtc = default;
        if (IsVisible)
            PaintTime(now);
    }

    private async void OnClockTick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        if (_visibleRange.Start != now.Date)
        {
            LayoutDays(scrollToNow: true);
        }
        UpdateTrayTime(now);
        if (IsVisible)
            PaintTime(now);
        if (_refreshRequested || Stopwatch.GetElapsedTime(_lastRefreshFinished) >= OutlookAccess.RefreshInterval(_calendarFailure))
        {
            await RefreshAsync(manual: false);
        }
    }

    private void PaintTime(DateTime now)
    {
        var utc = now.ToUniversalTime();
        if (utc >= _lastPaintedUtc && utc < _nextMeetingTransitionUtc &&
            utc.Ticks / TimeSpan.TicksPerMinute == _lastPaintedUtc.Ticks / TimeSpan.TicksPerMinute)
        {
            return;
        }

        _lastPaintedUtc = utc;
        _nextMeetingTransitionUtc = DateTime.MaxValue;
        foreach (var panel in _days.Values)
        {
            panel.View.UpdateTime(now);
            foreach (var appointment in panel.Appointments ?? [])
            {
                var transition = AgendaLayout.NextTransitionUtc(appointment, utc);
                if (transition < _nextMeetingTransitionUtc)
                    _nextMeetingTransitionUtc = transition;
            }
        }
    }

    private void UpdateTrayTime(DateTime now)
    {
        var snapshot = _readIsSlow || _calendarFailure is not null ? null : _snapshot;
        var nowUtc = now.ToUniversalTime();
        _tray.UpdateMeetingStatus(FreshDay(now), FreshDay(now.Date.AddDays(1)), now);
        UpdateMeetingReminders(now, snapshot);

        CalendarDay? FreshDay(DateTime date)
        {
            return TrayMeetingAvailability.FreshDay(_snapshot?.DayOn(date), nowUtc, CalendarDataMaximumAge, _readIsSlow, _calendarFailure is not null);
        }
    }

    private void PlayReminderSound(bool final) => AgendaReminderPlayback.Notify(_preferences.Reminders, final);

    private Task RefreshAsync(bool manual)
    {
        if (_closed)
        {
            return Task.CompletedTask;
        }
        if (manual)
        {
            _refreshRequested = true;
        }
        if (_opening || _activeRead is { IsCompleted: false } || _visibleRange.DayCount == 0)
        {
            return Task.CompletedTask;
        }

        _refreshRequested = false;
        var range = _visibleRange;
        // Read the calendar dates covered by both warnings even in the one-day view.
        double leadMinutes = Math.Max(_preferences.Reminders.FirstMinutes, TrayMeetingAvailability.NoticePeriod.TotalMinutes);
        var lookAhead = (DateTime.UtcNow + TimeSpan.FromMinutes(leadMinutes) + 2 * RefreshInterval).ToLocalTime().Date;
        int requiredDays = Math.Min(CalendarRange.MaximumDays, (lookAhead - range.Start).Days + 1);
        if (requiredDays > range.DayCount)
            range = range with { DayCount = requiredDays };
        return _activeRead = ReadVisibleDaysAsync(range, manual);
    }

    private async Task ReadVisibleDaysAsync(CalendarRange range, bool manual)
    {
        var readVersion = _calendarReadVersion;
        if (manual || _snapshot is null)
        {
            SetStatus("Обновление календаря…");
        }

        try
        {
            var operation = _outlook.ReadAsync(range.Start, range.End, _preferences.EffectiveConferenceDomains);
            if (await ShowOutlookDelayAsync(operation, "Outlook долго отвечает", readVersion) &&
                readVersion == _calendarReadVersion)
            {
                _readIsSlow = true;
                UpdateVisibleDays();
            }
            var read = await operation;
            if (_closed || readVersion != _calendarReadVersion)
            {
                return;
            }

            var readAt = DateTime.UtcNow;
            var snapshot = await Task.Run(() => new CalendarSnapshot(range, read, readAt));
            if (_closed || readVersion != _calendarReadVersion)
            {
                return;
            }
            if (!range.Intersects(_visibleRange))
            {
                _readIsSlow = false;
                UpdateVisibleDays();
                ShowCalendarStatus();
                return;
            }

            var today = _visibleRange.Start;
            var firstDataForToday = _snapshot?.DayOn(today) is null && snapshot.DayOn(today) is not null;
            _snapshot = snapshot.Merge(_snapshot, today);
            _calendarFailure = null;
            _readIsSlow = false;
            UpdateVisibleDays(scrollToNow: firstDataForToday);
            ShowCalendarStatus();
        }
        catch (Exception ex)
        {
            if (!_closed && readVersion == _calendarReadVersion)
            {
                _readIsSlow = false;
                if (range.Start == _visibleRange.Start)
                {
                    _calendarFailure = ex.Message;
                }
                UpdateVisibleDays();
                ShowCalendarStatus();
            }
        }
        finally
        {
            _readIsSlow = false;
            _lastRefreshFinished = Stopwatch.GetTimestamp();
        }
    }

    private async Task OpenAppointmentAsync(CalendarAppointment appointment, bool openSeries = false)
    {
        if (_closed || _opening)
        {
            return;
        }

        _opening = true;
        try
        {
            // Let the current read finish or time out before starting another Outlook operation.
            if (_activeRead is { IsCompleted: false } read)
            {
                await read;
            }
            if (_closed)
            {
                return;
            }

            var operation = _outlook.OpenAsync(appointment, openSeries);
            var warned = await ShowOutlookDelayAsync(operation,
                openSeries ? "Outlook долго открывает ряд встреч" : "Outlook долго открывает встречу");
            await operation;
            if (warned && !_closed)
            {
                ShowCalendarStatus();
            }
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                SetStatus(ex.Message, showWarning: true);
            }
        }
        finally
        {
            _opening = false;
        }
    }

    private void OpenMeetingLink(Uri address)
    {
        if (!_closed && !ConferenceLaunch.Open(address, _preferences, TryShellOpen))
            SetStatus("Не удалось открыть ссылку на ВКС", showWarning: true);
    }

    private void OpenMeetingInBrowser(Uri address)
    {
        if (!_closed && !TryShellOpen(address.OriginalString))
            SetStatus("Не удалось открыть ссылку на ВКС", showWarning: true);
    }

    internal static bool HasConferenceHandler(string protocol)
    {
        if (protocol is not ("trueconf" or "jitsi-meet"))
            return false;
        try
        {
            using var handler = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(protocol + @"\shell\open\command");
            return handler?.GetValue(null) is string command && !string.IsNullOrWhiteSpace(command);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            return false;
        }
    }

    private static bool TryShellOpen(string target)
    {
        try
        {
            string? protocol = target.StartsWith("trueconf:", StringComparison.Ordinal) ? "trueconf" :
                target.StartsWith("jitsi-meet:", StringComparison.Ordinal) ? "jitsi-meet" : null;
            if (protocol is not null && !HasConferenceHandler(protocol))
                return false;
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            // A successful shell handoff may return no process when an existing application handles it.
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private async Task<bool> ShowOutlookDelayAsync(Task operation, string message, int? readVersion = null)
    {
        using var delayCancellation = new CancellationTokenSource();
        var delay = Task.Delay(OutlookDelay, delayCancellation.Token);
        if (await Task.WhenAny(operation, delay) == operation)
        {
            delayCancellation.Cancel();
            return false;
        }
        if (_closed || (readVersion.HasValue && readVersion != _calendarReadVersion))
        {
            return false;
        }

        var details = $"{message}. Проверьте, открыто ли диалоговое окно в классическом Outlook.";
        SetStatus(message, details, showWarning: true);
        return true;
    }

    private void ShowCalendarStatus()
    {
        if (_calendarFailure is { } failure)
        {
            bool waiting = String.Equals(failure,OutlookAccess.BusyMessage,StringComparison.Ordinal);
            var message = waiting ? "Ожидание доступа к Outlook · повтор автоматически"
                : _snapshot?.HasDataIn(_visibleRange) == true
                ? "Ошибка Outlook · показаны предыдущие данные"
                : failure;
            SetStatus(message, failure, showWarning: !waiting);
        }
        else if (_snapshot?.HasPartialDaysIn(_visibleRange) == true)
        {
            SetStatus("Данные неполные", "Outlook пропустил часть встреч. Наведите указатель на заголовок дня, чтобы узнать время чтения.",
                showWarning: true);
        }
        else if (_refreshRequested)
        {
            SetStatus("Обновление календаря…");
        }
        else
        {
            SetStatus(null);
        }
    }

    private void SetStatus(string? message, string? details = null, bool showWarning = false)
    {
        bool warningChanged = showWarning &&
            (WarningSurface.Visibility != Visibility.Visible || _status != (message, details));
        _status = (message, details);
        WarningSurface.Visibility = showWarning ? Visibility.Visible : Visibility.Collapsed;
        WarningText.Text = showWarning ? message : string.Empty;
        WarningSurface.ToolTip = details ?? message;
        AutomationProperties.SetName(WarningText, details ?? message ?? string.Empty);
        if (warningChanged && UIElementAutomationPeer.FromElement(WarningText) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ApplyCalendarScale()
    {
        double scale = AgendaCalendarScale.Normalize(_preferences.CalendarScale) / 100d;
        if (DaysGrid.LayoutTransform.Value.M11 == scale)
            return;

        // The layout pass measures the day grid in unscaled units and reflows its columns inside the fixed window.
        if (scale == 1)
        {
            DaysGrid.LayoutTransform = Transform.Identity;
        }
        else
        {
            var transform = new ScaleTransform(scale, scale);
            transform.Freeze();
            DaysGrid.LayoutTransform = transform;
        }
    }

    private void OnDaysSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_ready && e.WidthChanged)
        {
            LayoutDays();
        }
    }

    private void LayoutDays(bool scrollToNow = false, bool rebuild = false)
    {
        var columns = AgendaLayout.ColumnsForWidth(DaysGrid.ActualWidth);
        var rows = _preferences.Rows;
        var range = new CalendarRange(DateTime.Today, columns * rows);
        var viewMode = _preferences.ViewMode;
        var appearance = _preferences.Appearance;
        var workHours = _preferences.WorkHours;
        var workHoursChanged = viewMode != AgendaViewMode.List && workHours != _visibleWorkHours;
        var lunchBreak = _preferences.LunchBreak;
        var lunchChanged = viewMode != AgendaViewMode.List && lunchBreak != _visibleLunchBreak;
        var dateChanged = range.Start != _visibleRange.Start;
        var shapeChanged = _visibleColumns != columns || _visibleRows != rows;
        var viewChanged = rebuild || viewMode != _visibleViewMode || (viewMode == AgendaViewMode.WorkHours && workHoursChanged);
        var contrastColors = _highContrast ? ReadContrastColors() : null;
        var appearanceChanged = appearance != _visibleAppearance || _isDark != _visibleDark ||
            contrastColors != _visibleContrastColors;
        if (!dateChanged && !shapeChanged && !viewChanged && !workHoursChanged && !lunchChanged && !appearanceChanged)
        {
            return;
        }

        scrollToNow = (scrollToNow || viewChanged || _days.Count == 0) &&
            (viewMode != AgendaViewMode.List || _snapshot?.AppointmentsOn(range.Start) is not null);
        var rangeChanged = range != _visibleRange;
        _nextMeetingTransitionUtc = default;
        _refreshRequested |= rangeChanged;
        _visibleRange = range;
        if (dateChanged)
        {
            _snapshot = _snapshot?.RetainFrom(range.Start);
        }
        if ((rangeChanged || rebuild) && !_readIsSlow && !_opening)
        {
            ShowCalendarStatus();
        }
        _visibleColumns = columns;
        _visibleRows = rows;
        _visibleViewMode = viewMode;
        _visibleAppearance = appearance;
        _visibleDark = _isDark;
        _visibleContrastColors = contrastColors;
        _visibleWorkHours = workHours;
        _visibleLunchBreak = lunchBreak;
        // Preserve the viewport of any date that disappears when the day grid fits fewer columns.
        DateTime retainedEnd = range.Start.AddDays(CalendarRange.MaximumDays);
        if (viewChanged)
        {
            _dayPositions.Clear();
        }
        else if (dateChanged)
        {
            foreach (var date in _dayPositions.Keys.Where(date => date < range.Start || date >= retainedEnd).ToArray())
                _dayPositions.Remove(date);
        }
        (DateTime Date, CalendarAppointment Appointment, IInputElement Element)? meetingFocus = null;
        foreach (var date in _days.Keys.ToArray())
        {
            if (viewChanged || appearanceChanged || workHoursChanged || lunchChanged || dateChanged || date < range.Start || date >= range.End)
            {
                var view = _days[date].View;
                if (!viewChanged && date >= range.Start && date < retainedEnd)
                {
                    _dayPositions.TryAdd(date, (view.ScrollOffset, (view as AgendaDayView)?.SelectedAppointment,
                        (view as AgendaTimelineView)?.AllDayScrollOffset));
                    if (date < range.End && view is AgendaTimelineView { FocusedMeeting: { } focus })
                        meetingFocus = (date, focus.Appointment, focus.Element);
                }
                DaysGrid.Children.Remove(view.Element);
                _days.Remove(date);
            }
        }

        if (shapeChanged)
        {
            SetGridDimensions(columns, rows);
        }
        var now = DateTime.Now;
        for (var index = 0; index < range.DayCount; index++)
        {
            var date = range.Start.AddDays(index);
            if (!_days.TryGetValue(date, out var panel))
            {
                var actions = new MeetingCardActions(appointment => OpenAppointmentAsync(appointment),
                    appointment => OpenAppointmentAsync(appointment, openSeries: true),
                    OpenMeetingLink, _dock.SetMeetingMenuOpen) { Dark = _isDark,
                        OpenBrowser = OpenMeetingInBrowser, ConferenceLabel = _preferences.ConferenceLabel,
                        HasNativeTarget = address => ConferenceLaunch.NativeTarget(address, _preferences) is not null };
                IAgendaDayView view = viewMode == AgendaViewMode.List
                    ? new AgendaDayView(date, range.Start, actions, appearance, dark: _isDark, highContrast: _highContrast)
                    : new AgendaTimelineView(date, range.Start, actions, workHours, lunchBreak, appearance,
                        showFullDay: viewMode == AgendaViewMode.Timeline, dark: _isDark, highContrast: _highContrast);
                panel = new DayPanel(view);
                _days.Add(date, panel);
                DaysGrid.Children.Add(view.Element);
                UpdateDay(panel, now);
                if (_dayPositions.ContainsKey(date))
                    RestoreDayViewport(view, date, restoreTimedScroll: !(scrollToNow && index == 0));
            }
            int row = index / columns;
            if (panel.View is AgendaTimelineView timeline)
                timeline.AlignHeaderInRow(row);
            Grid.SetRow(panel.View.Element, row * 2);
            Grid.SetColumn(panel.View.Element, (index % columns) * 2);
        }

        if (scrollToNow)
        {
            _days[range.Start].View.ScrollToCurrentTime();
        }
        if (meetingFocus is { } focusToRestore && _days[focusToRestore.Date].View is AgendaTimelineView restoredView)
            restoredView.RestoreMeetingFocus(focusToRestore.Appointment, focusToRestore.Element);
    }

    private void RestoreDayViewport(IAgendaDayView view, DateTime date, bool restoreTimedScroll)
    {
        if (view.Element.IsLoaded)
            Restore();
        else
            view.Element.Loaded += RestoreWhenLoaded;

        void RestoreWhenLoaded(object sender, RoutedEventArgs args)
        {
            view.Element.Loaded -= RestoreWhenLoaded;
            Restore();
        }

        void Restore()
        {
            if (!_days.TryGetValue(date, out var current) || !ReferenceEquals(current.View, view) ||
                !_dayPositions.Remove(date, out var position))
                return;

            if (restoreTimedScroll)
                view.RestoreScroll(position.Scroll);
            if (view is AgendaDayView list && position.Selection is { } appointment)
                list.RestoreSelection(appointment);
            if (view is AgendaTimelineView timeline && position.AllDayScroll is { } allDayScroll)
                timeline.RestoreAllDayScroll(allDayScroll);
        }
    }

    private void SetGridDimensions(int columns, int rows)
    {
        DaysGrid.ColumnDefinitions.Clear();
        DaysGrid.RowDefinitions.Clear();
        var stretch = new GridLength(1, GridUnitType.Star);
        for (var column = 0; column < columns; column++)
        {
            if (column > 0)
            {
                DaysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AgendaLayout.ColumnGap) });
            }
            DaysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = stretch });
        }
        for (var row = 0; row < rows; row++)
        {
            if (row > 0)
            {
                DaysGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            }
            DaysGrid.RowDefinitions.Add(new RowDefinition { Height = stretch });
        }
    }

    private void UpdateVisibleDays(bool scrollToNow = false)
    {
        _nextMeetingTransitionUtc = default;
        var now = DateTime.Now;
        UpdateTrayTime(now);
        foreach (var panel in _days.Values)
        {
            UpdateDay(panel, now);
        }
        if (scrollToNow && _days.TryGetValue(_visibleRange.Start, out var today))
        {
            today.View.ScrollToCurrentTime();
        }
    }

    private void UpdateDay(DayPanel panel, DateTime now)
    {
        var day = _snapshot?.DayOn(panel.View.Date);
        var appointments = day?.Appointments ?? [];
        var emptyMessage = day switch
        {
            { IsPartial: true, LastCompleteReadAt: not null } => "В сохранённых данных встреч нет",
            { IsPartial: true } => "Данные неполные",
            not null => "Встреч нет",
            _ when String.Equals(_calendarFailure,OutlookAccess.BusyMessage,StringComparison.Ordinal) => "Ожидание доступа к Outlook…",
            _ when _calendarFailure is not null || _readIsSlow => "Данные недоступны",
            _ => "Загрузка календаря…"
        };
        var dayStatus = day switch
        {
            { IsPartial: true, LastCompleteReadAt: { } completeReadAt } =>
                $"Сохранённые данные от {FormatCalendarReadTime(completeReadAt)}. Неполное чтение {FormatCalendarReadTime(day.LastReadAt)}.",
            { IsPartial: true } => $"Неполные данные от {FormatCalendarReadTime(day.LastReadAt)}. Полного чтения ещё не было.",
            not null => $"Полные данные от {FormatCalendarReadTime(day.LastReadAt)}",
            _ => emptyMessage
        };
        if (!Equals(panel.View.DayHeader.ToolTip, dayStatus))
        {
            panel.View.DayHeader.ToolTip = dayStatus;
            AutomationProperties.SetHelpText(panel.View.DayHeader, dayStatus);
        }
        if (panel.Appointments is null || !panel.Appointments.SequenceEqual(appointments) ||
            (appointments.Count == 0 && panel.EmptyMessage != emptyMessage))
        {
            panel.View.Populate(appointments, emptyMessage);
        }
        panel.Appointments = appointments;
        panel.EmptyMessage = emptyMessage;
        panel.View.SetStatisticsAvailability(day is not null,
            day is { IsPartial: false } && _calendarFailure is null && !_readIsSlow);
        panel.View.UpdateTime(now);
    }

    internal static string FormatCalendarReadTime(DateTime time) =>
        time.ToLocalTime().ToString("dd.MM.yyyy 'в' HH:mm", Russian);

    private void ShowSettings()
    {
        if (_closed)
            return;

        if (_settingsDialog is { } existing)
        {
            existing.Activate();
            return;
        }

        using var dialog = new AgendaSettingsDialog(_preferences with { }, _dock.GetMonitors());
        _settingsDialog = dialog;
        _dock.SuspendAutoHide(true);
        try
        {
            var owner = new SettingsOwner(new WindowInteropHelper(this).Handle);
            if (dialog.ShowDialog(owner) == Forms.DialogResult.OK && !_closed)
                ApplySettings(dialog.Preferences);
        }
        finally
        {
            _settingsDialog = null;
            _dock.SuspendAutoHide(false);
            if (dialog.RememberWindowGeometry(_preferences))
            {
                _dirty = true;
                SavePreferences();
            }
        }
    }

    private void ApplySettings(AgendaPreferences preferences)
    {
        bool conferenceDomainsChanged = !_preferences.EffectiveConferenceDomains.SequenceEqual(
            preferences.EffectiveConferenceDomains, StringComparer.OrdinalIgnoreCase);
        bool manualDomainsChanged = !_preferences.ConferenceDomains.SequenceEqual(
            preferences.ConferenceDomains, StringComparer.OrdinalIgnoreCase);
        bool serversChanged = !_preferences.ConfiguredTrueConfServers.SequenceEqual(preferences.ConfiguredTrueConfServers);
        bool ownersChanged = !_preferences.ConfiguredConferenceOwners.SequenceEqual(preferences.ConfiguredConferenceOwners);
        bool remindersChanged = preferences.Reminders != _preferences.Reminders;
        bool reminderHorizonChanged = preferences.Reminders.FirstMinutes != _preferences.Reminders.FirstMinutes;
        if (!conferenceDomainsChanged && !manualDomainsChanged && !serversChanged && !ownersChanged && (preferences with
        {
            ConferenceDomains = _preferences.ConferenceDomains,
            ConferenceOwners = _preferences.ConferenceOwners,
            TrueConfServers = _preferences.TrueConfServers,
            SettingsWidth = _preferences.SettingsWidth,
            SettingsHeight = _preferences.SettingsHeight,
            SettingsLocation = _preferences.SettingsLocation
        }) == _preferences)
            return;

        _preferences.Side = preferences.Side;
        _preferences.Mode = preferences.Mode;
        _preferences.ViewMode = preferences.ViewMode;
        _preferences.CalendarScale = preferences.CalendarScale;
        _preferences.Appearance = preferences.Appearance;
        _preferences.ColorMode = preferences.ColorMode;
        _preferences.WorkHours = preferences.WorkHours;
        _preferences.LunchBreak = preferences.LunchBreak;
        _preferences.Rows = preferences.Rows;
        _preferences.BackgroundOpacity = preferences.BackgroundOpacity;
        _preferences.ConferenceDomains = preferences.ConferenceDomains;
        _preferences.ConferenceOwners = preferences.ConfiguredConferenceOwners;
        _preferences.PreferTrueConf = preferences.PreferTrueConf;
        _preferences.PreferJitsi = preferences.PreferJitsi;
        _preferences.TrueConfServer = preferences.TrueConfServer;
        _preferences.TrueConfShortLinks = preferences.TrueConfShortLinks;
        _preferences.TrueConfServers = preferences.ConfiguredTrueConfServers;
        _preferences.Reminders = preferences.Reminders;
        if (_preferences.Width != preferences.Width || _preferences.Height != preferences.Height)
        {
            _preferences.Width = preferences.Width;
            _preferences.Height = preferences.Height;
            Width = preferences.Width;
            Height = preferences.Height;
        }
        if (!string.Equals(_preferences.MonitorDeviceName, preferences.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
        {
            _preferences.MonitorDeviceName = preferences.MonitorDeviceName;
            _dock.SelectMonitor(_preferences.MonitorDeviceName);
        }
        UpdateResizeSide();
        _dock.Apply(_preferences.Side, _preferences.Mode);
        ApplyAppearance();
        ApplyCalendarScale();
        LayoutDays();
        if (conferenceDomainsChanged)
        {
            _calendarReadVersion++;
            _readIsSlow = false;
            _snapshot = _snapshot?.RestrictConferenceLinks(preferences.EffectiveConferenceDomains);
            UpdateVisibleDays();
            _ = RefreshAsync(manual: true);
        }
        if (ownersChanged || serversChanged)
        {
            foreach (var panel in _days.Values) panel.View.RefreshConferenceLabels();
            if (_reminderWindow is { } reminders)
                foreach (var card in reminders.Cards) card.RefreshConferenceLabel();
        }
        if (remindersChanged)
        {
            UpdateTrayTime(DateTime.Now);
            RefreshMeetingReminderPlacement();
            if (reminderHorizonChanged)
            {
                _refreshRequested = true;
                _ = RefreshAsync(manual: false);
            }
        }
        QueueSave();
    }

    private static (Color Window, Color WindowText, Color Control, Color ControlText, Color Highlight, Color HighlightText)?
        ReadContrastColors() => (SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.ControlColor,
            SystemColors.ControlTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor);

    private void ApplyAppearance() => ApplyCalendarAppearance(SystemParameters.HighContrast);

    private void ApplyCalendarAppearance(bool highContrast)
    {
        bool nikaS = _preferences.Appearance == AgendaAppearance.NikaS;
        _highContrast = highContrast;
        _isDark = !highContrast && AgendaTheme.IsDark(_preferences.ColorMode);
        _dock.ApplyAppearance(_isDark, highContrast);
        PanelSurface.CornerRadius = new CornerRadius(nikaS ? 12 : 16);
        WarningSurface.CornerRadius = new CornerRadius(nikaS ? 6 : 0);
        if (highContrast)
        {
            BackgroundBrush.Opacity = 1;
            BackgroundBrush.Color = SystemColors.WindowColor;
            Foreground = PanelSurface.BorderBrush = SystemColors.WindowTextBrush;
            WarningSurface.Background = SystemColors.HighlightBrush;
            WarningSurface.BorderBrush = SystemColors.WindowTextBrush;
            WarningSurface.BorderThickness = new Thickness(1);
            WarningText.Foreground = SystemColors.HighlightTextBrush;
            Resources["GripBrush"] = SystemColors.WindowTextBrush;
            Resources["ActiveGripBrush"] = SystemColors.HighlightBrush;
            return;
        }

        BackgroundBrush.Opacity = _preferences.BackgroundOpacity;
        BackgroundBrush.Color = _isDark ? ((SolidColorBrush)Dark.Canvas).Color
            : nikaS ? AgendaNikaSColors.CanvasColor : Color.FromRgb(0xF1, 0xF7, 0xFB);
        PanelSurface.BorderBrush = _isDark ? Dark.Border : nikaS ? AgendaNikaSColors.Border : ClassicBorder;
        Foreground = _isDark ? Dark.Ink : nikaS ? AgendaNikaSColors.Ink : ClassicInk;
        WarningSurface.Background = _isDark ? DarkWarningSurface : nikaS ? NikaSWarningSurface : ClassicWarning;
        WarningSurface.BorderBrush = _isDark ? DarkWarningBorder : nikaS ? NikaSWarningBorder : null;
        WarningSurface.BorderThickness = new Thickness(_isDark || nikaS ? 1 : 0);
        WarningText.Foreground = _isDark ? DarkWarningInk : LightWarningInk;
        Resources["GripBrush"] = _isDark ? Dark.Secondary : nikaS ? AgendaNikaSColors.Secondary : ClassicGrip;
        Resources["ActiveGripBrush"] = _isDark ? Dark.Ink : nikaS ? AgendaNikaSColors.Ink : ClassicActiveGrip;
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && MoveGrip.IsDragging)
        {
            e.Handled = true;
            MoveGrip.CancelDrag();
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            _ = RefreshAsync(manual: true);
        }
    }

    private void UpdateResizeSide()
    {
        ResizeGrip.HorizontalAlignment = _preferences.Side == DockSide.Right
            ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    private void OnMoveStarted(object sender, DragStartedEventArgs e)
    {
        if (!_dock.BeginMove())
            MoveGrip.CancelDrag();
    }

    private void OnMoveDelta(object sender, DragDeltaEventArgs e) => _dock.MoveToPointer();

    private void OnMoveCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_dock.EndMove(e.Canceled || _closed) is not { } placement)
            return;

        if (_preferences.Side == placement.Side &&
            string.Equals(_preferences.MonitorDeviceName, placement.DeviceName, StringComparison.OrdinalIgnoreCase))
            return;

        _preferences.Side = placement.Side;
        _preferences.MonitorDeviceName = placement.DeviceName;
        UpdateResizeSide();
        QueueSave();
    }

    private void OnResizeStarted(object sender, DragStartedEventArgs e)
    {
        _dock.SuspendAutoHide(true);
        _resizeStartX = PointToScreen(Mouse.GetPosition(this)).X;
        _resizeStartWidth = ActualWidth;
        _resizeDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
    }

    private void OnResizeDelta(object sender, DragDeltaEventArgs e)
    {
        var x = PointToScreen(Mouse.GetPosition(this)).X;
        var delta = (x - _resizeStartX) / _resizeDpi;
        var direction = _preferences.Side == DockSide.Right ? -1 : 1;
        var width = Math.Clamp(_resizeStartWidth + direction * delta, MinWidth, Math.Min(MaxWidth, 1500));
        Width = width;
    }

    private void OnResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        _dock.SuspendAutoHide(false);
        _preferences.Width = Width;
        QueueSave();
    }

    private void OnHeightResizeStarted(object sender, DragStartedEventArgs e)
    {
        _dock.SuspendAutoHide(true);
        _resizeStartY = PointToScreen(Mouse.GetPosition(this)).Y;
        _resizeStartHeight = ActualHeight;
        _resizeDpi = VisualTreeHelper.GetDpi(this).DpiScaleY;
    }

    private void OnHeightResizeDelta(object sender, DragDeltaEventArgs e)
    {
        var y = PointToScreen(Mouse.GetPosition(this)).Y;
        var delta = (y - _resizeStartY) / _resizeDpi;
        Height = Math.Clamp(_resizeStartHeight + delta, MinHeight, Math.Min(MaxHeight, 3000));
    }

    private void OnHeightResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        _dock.SuspendAutoHide(false);
        _preferences.Height = Height;
        QueueSave();
    }

    private void QueueSave()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SavePreferences()
    {
        _saveTimer.Stop();
        if (!_dirty)
        {
            return;
        }

        try
        {
            _preferences.Save();
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("Не удалось сохранить настройки", showWarning: true);
        }
    }

    private sealed class DayPanel(IAgendaDayView view)
    {
        public IAgendaDayView View { get; } = view;
        public IReadOnlyList<CalendarAppointment>? Appointments { get; set; }
        public string? EmptyMessage { get; set; }
    }

    private sealed record SettingsOwner(nint Handle) : Forms.IWin32Window;
}
