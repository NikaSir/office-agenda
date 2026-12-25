using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static OutlookAgenda.AgendaDayView;
using static OutlookAgenda.AgendaTimelineLayout;
using Dark = OutlookAgenda.AgendaCalendarDarkPalette;

namespace OutlookAgenda;

internal sealed class AgendaTimelineView : IAgendaDayView
{
    private const double RulerWidth = 48;
    private const double RulerLabelRight = RulerWidth - 14;
    private const double MaxMeetingGutter = 2;
    private const double MeetingCornerRadius = 3;
    private const double NikaSMeetingCornerRadius = 9;
    private const double BandRightInset = MaxMeetingGutter + MeetingCornerRadius;
    private const double InstantBlockHeight = 2;
    private const double AllDayBottomSpacing = 4;
    private const double CompactAllDayBottomSpacing = 1;
    private static readonly Brush Paper = Color(0xDBF5F9FC);
    private static readonly Brush Muted = Color(0xFF49647A);
    private static readonly Brush Ink = Color(0xFF192F40);
    private static readonly Brush Accent = Color(0xFF176997);
    private static readonly Brush MajorTick = Color(0xFFB4C7D5);
    private static readonly Brush MinorTick = Color(0xFFDAE4EC);
    private static readonly Brush LunchBackground = Color(0xBFFFEED3);
    private static readonly Brush LunchRulerBackground = Color(0xFFF9DEAC);
    private static readonly Brush NonWorkingBackground = Color(0xBFE1E8F0);
    private static readonly Brush NonWorkingRulerBackground = Color(0xFFD8E1EB);
    private static readonly Brush ActiveBackground = Color(0xFFE0F3FB);
    private static readonly Brush HoverBackground = Color(0xFFF0F9FF);
    private static readonly Brush NikaSRulerPaper = Color(0xFFF3F4F6);
    private static readonly Brush NikaSMinorTick = Color(0xFFE6E8ED);
    private static readonly Brush NikaSActiveFill = Color(0xFFD8EAFE);
    private static readonly Brush NikaSActiveStripe = Color(0xFF287FC7);
    private static readonly Brush NikaSHover = Color(0xFFF5F8FC);

    private readonly MeetingCardActions _actions;
    private readonly bool _isToday;
    private readonly AgendaWorkHours _workHours;
    private readonly AgendaLunchBreak _lunchBreak;
    private readonly bool _showFullDay;
    private readonly bool _useNikaS;
    private readonly bool _dark;
    private readonly bool _highContrast;
    private readonly AgendaStatisticsPresenter _statistics;
    private readonly ScrollViewer _scroll;
    private readonly ScrollViewer _allDayScroll;
    private readonly RowDefinition _timelineHeader = new() { Height = GridLength.Auto };
    private readonly Grid _surface;
    private readonly Canvas _blocks = new() { ClipToBounds = true };
    private readonly TimeRuler _ruler;
    private readonly CurrentTimeLine _line;
    private readonly StackPanel _allDayItems = new();
    private readonly TextBlock _allDayLabel = Text("Весь день", 11, Muted);
    private readonly DockPanel _allDay = new()
    {
        Background = Paper,
        ClipToBounds = true,
        Visibility = Visibility.Collapsed
    };
    private readonly TextBlock _notice = Text("", 12, Muted);
    private readonly TextBlock _compactNotice = Text("ⓘ", 12, Accent);
    private readonly ContextMenu _menuPlaceholder = new();
    private readonly List<TimelineMeeting> _meetings = [];
    private readonly List<(AgendaTimelineBlock Block, TimelineMeeting Card)> _placements = [];
    private AgendaTimelineDay _day;
    private DateTime _nowUtc = DateTime.UtcNow;
    private bool _initialScrollSet;
    private bool _compactHeight;

    public DateTime Date { get; }
    public FrameworkElement DayHeader { get; }
    public FrameworkElement Element { get; }
    public double ScrollOffset => _scroll.VerticalOffset;
    internal double AllDayScrollOffset => _allDayScroll.VerticalOffset;
    internal (CalendarAppointment Appointment, IInputElement Element)? FocusedMeeting =>
        Element.IsKeyboardFocusWithin && Keyboard.FocusedElement is TimelineMeeting card
            ? (card.Appointment, card) : null;

    internal void RestoreMeetingFocus(CalendarAppointment appointment, IInputElement previous)
    {
        var fallback = Keyboard.FocusedElement;
        QueueAfterLayout(() =>
        {
            var focused = Keyboard.FocusedElement;
            if (Window.GetWindow(Element) is { IsActive: true } owner &&
                (focused is null || ReferenceEquals(focused, owner) || ReferenceEquals(focused, previous) ||
                    ReferenceEquals(focused, fallback)))
                _meetings.FirstOrDefault(card => AgendaLayout.SameOccurrence(card.Appointment, appointment))?.Focus();
        });
    }

    public AgendaTimelineView(DateTime date, DateTime firstDay, MeetingCardActions actions, AgendaWorkHours workHours,
        AgendaLunchBreak lunchBreak, AgendaAppearance appearance, bool showFullDay)
        : this(date, firstDay, actions, workHours, lunchBreak, appearance, showFullDay, dark: false)
    {
    }

    public AgendaTimelineView(DateTime date, DateTime firstDay, MeetingCardActions actions, AgendaWorkHours workHours,
        AgendaLunchBreak lunchBreak, AgendaAppearance appearance, bool showFullDay, bool dark)
        : this(date, firstDay, actions, workHours, lunchBreak, appearance, showFullDay, dark, highContrast: false)
    {
    }

    public AgendaTimelineView(DateTime date, DateTime firstDay, MeetingCardActions actions, AgendaWorkHours workHours,
        AgendaLunchBreak lunchBreak, AgendaAppearance appearance, bool showFullDay, bool dark, bool highContrast)
    {
        Date = date.Date;
        _isToday = Date == firstDay;
        _actions = actions;
        _workHours = workHours;
        _lunchBreak = lunchBreak;
        _showFullDay = showFullDay;
        _useNikaS = appearance == AgendaAppearance.NikaS;
        _dark = dark;
        _highContrast = highContrast;
        _ruler = new TimeRuler(_useNikaS, dark, highContrast);
        _line = new CurrentTimeLine(_useNikaS, dark, highContrast) { Visibility = Visibility.Collapsed };
        _statistics = new AgendaStatisticsPresenter(Date, appearance, dark, highContrast);
        _day = BuildForDay([], Date, workHours: _workHours, lunchBreak: _lunchBreak, showFullDay: _showFullDay);

        if (_useNikaS)
        {
            _allDay.Background = AgendaNikaSColors.Surface;
            _allDayLabel.Foreground = _notice.Foreground = _compactNotice.Foreground = AgendaNikaSColors.Secondary;
            _allDayLabel.FontWeight = FontWeights.SemiBold;
        }
        if (dark)
        {
            _allDay.Background = Dark.Surface;
            _allDayLabel.Foreground = _notice.Foreground = Dark.Secondary;
            _compactNotice.Foreground = Dark.Accent;
        }
        if (highContrast)
        {
            _allDay.Background = SystemColors.WindowBrush;
            _allDayLabel.Foreground = _notice.Foreground = _compactNotice.Foreground = SystemColors.WindowTextBrush;
        }
        _compactNotice.Margin = _useNikaS ? new Thickness(5, 0, 0, 0) : new Thickness(0, 0, 5, 0);
        _compactNotice.VerticalAlignment = VerticalAlignment.Center;
        _compactNotice.Visibility = Visibility.Collapsed;
        DayHeader = CreateDayHeader(Date, firstDay, _statistics, out string dayName, _compactNotice, appearance, dark,
            highContrast);
        _allDayLabel.TextWrapping = TextWrapping.NoWrap;
        _allDayLabel.Margin = new Thickness(0, 5, 0, 0);
        AutomationProperties.SetAutomationId(_allDayLabel, "AgendaAllDayLabel");
        AutomationProperties.SetName(_allDayLabel, _allDayLabel.Text);
        var allDayCaption = new Border
        {
            Width = RulerWidth,
            Padding = new Thickness(1, 0, 1, 0),
            Child = new Viewbox
            {
                Child = _allDayLabel,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top
            }
        };
        DockPanel.SetDock(allDayCaption, Dock.Left);
        _allDay.Children.Add(allDayCaption);
        _allDayScroll = new ScrollViewer
        {
            Content = _allDayItems,
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetName(_allDayScroll, $"{dayName}, события на весь день");
        AutomationProperties.SetLabeledBy(_allDayScroll, _allDayLabel);
        _allDay.Children.Add(_allDayScroll);
        _allDay.Margin = new Thickness(0, 0, 0, AllDayBottomSpacing);
        _allDay.MaxHeight = AllDaySectionLimit(double.PositiveInfinity) - AllDayBottomSpacing;

        _notice.Background = highContrast ? SystemColors.WindowBrush
            : dark ? Dark.Surface : _useNikaS ? AgendaNikaSColors.Surface : Paper;
        _notice.Padding = new Thickness(5, 2, 5, 2);
        _notice.TextTrimming = TextTrimming.CharacterEllipsis;
        _notice.Margin = new Thickness(0, 0, 0, 4);
        _notice.Visibility = Visibility.Collapsed;

        _surface = new Grid { Background = Brushes.Transparent, ClipToBounds = true };
        _surface.Children.Add(_ruler);
        if (_useNikaS)
            _surface.Children.Add(_line);
        _blocks.Margin = new Thickness(RulerWidth, 0, 0, 0);
        _surface.Children.Add(_blocks);
        if (!_useNikaS)
            _surface.Children.Add(_line);
        _blocks.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                PlaceBlocks();
        };
        _scroll = new ScrollViewer
        {
            Content = _surface,
            Focusable = true,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly
        };
        var viewName = _showFullDay ? "шкала времени" : "рабочее время";
        AutomationProperties.SetName(_scroll, $"{dayName}, {viewName}");

        var header = new StackPanel();
        header.Children.Add(DayHeader);
        header.Children.Add(_notice);
        header.Children.Add(_allDay);

        var body = new Grid();
        body.RowDefinitions.Add(_timelineHeader);
        body.RowDefinitions.Add(new RowDefinition());
        body.Children.Add(header);
        Grid.SetRow(_scroll, 1);
        body.Children.Add(_scroll);
        body.SizeChanged += (_, e) =>
        {
            UpdateCompactMode(e.NewSize);
            FitAllDayViewport();
        };
        DayHeader.SizeChanged += (_, _) => FitAllDayViewport();
        _notice.SizeChanged += (_, _) => FitAllDayViewport();
        body.PreviewKeyDown += OnNavigation;
        Element = body;

        UpdateScale();
        body.Loaded += InitialScroll;
    }

    public void RefreshConferenceLabels()
    {
        foreach (var card in _meetings) card.RefreshConferenceLabel();
    }

    public void Populate(IReadOnlyList<CalendarAppointment> appointments, string emptyMessage)
    {
        _statistics.SetAppointments(appointments, _nowUtc);
        var previousFocus = Element.IsKeyboardFocusWithin ? Keyboard.FocusedElement as TimelineMeeting : null;
        _day = BuildForDay(appointments, Date, workHours: _workHours, lunchBreak: _lunchBreak, showFullDay: _showFullDay);
        var reusableCards = new Dictionary<CalendarAppointment, TimelineMeeting>(_meetings.Count);
        foreach (var card in _meetings)
            reusableCards.TryAdd(card.Appointment, card);

        _blocks.Children.Clear();
        _allDayItems.Children.Clear();
        _placements.Clear();
        _meetings.Clear();
        UpdateScale();

        foreach (var appointment in appointments.Where(appointment => appointment.IsAllDay))
        {
            var card = AddMeeting(appointment, 25, reusableCards);
            card.Margin = new Thickness(1, 0, 2, 1);
            _allDayItems.Children.Add(card);
        }
        bool hasAllDay = _allDayItems.Children.Count > 0;
        _allDay.Visibility = hasAllDay ? Visibility.Visible : Visibility.Collapsed;

        foreach (var block in _day.Blocks)
        {
            var y = block.StartMinute * PixelsPerMinute;
            var durationHeight = (block.EndMinute - block.StartMinute) * PixelsPerMinute;
            var height = Math.Min(_surface.Height - y, durationHeight > 0 ? durationHeight : InstantBlockHeight);
            var card = AddMeeting(block.Appointment, height, reusableCards);
            Canvas.SetTop(card, y);
            _blocks.Children.Add(card);
            _placements.Add((block, card));
        }
        PlaceBlocks();

        _notice.Text = appointments.Count == 0 ? emptyMessage
            : !_showFullDay && _day.DurationMinutes <= 0 ? "Рабочий интервал недоступен"
            : _day.HiddenAppointments == 0 ? ""
            : !hasAllDay && _day.Blocks.Count == 0 ? "Встречи есть только вне рабочего времени"
            : "Есть встречи вне рабочего времени";
        UpdateNoticePlacement();
        if (previousFocus is not null)
        {
            var matching = _meetings.FirstOrDefault(card =>
                AgendaLayout.SameOccurrence(card.Appointment, previousFocus.Appointment));
            if (matching is not null)
            {
                QueueAfterLayout(() =>
                {
                    if (matching.IsLoaded && (Element.IsKeyboardFocusWithin
                        || Keyboard.FocusedElement is null || ReferenceEquals(Keyboard.FocusedElement, previousFocus)))
                        matching.Focus();
                });
            }
        }
    }

    public void SetStatisticsAvailability(bool hasData, bool isComplete) =>
        _statistics.SetAvailability(hasData, isComplete);

    internal void AlignHeaderInRow(int row) => _timelineHeader.SharedSizeGroup = $"TimelineHeader{row}";

    private void UpdateCompactMode(Size availableSize)
    {
        _statistics.UpdateLayout(availableSize);
        UpdateNoticePlacement();

        bool compact = availableSize.Height < AgendaStatisticsPresenter.CompactDayHeight;
        if (_compactHeight == compact)
            return;

        _compactHeight = compact;
        _allDayLabel.FontSize = compact ? 10 : 11;
        _allDayLabel.Margin = new Thickness(0, compact ? 1 : 5, 0, 0);
        _allDay.Margin = new Thickness(0, 0, 0, compact ? CompactAllDayBottomSpacing : AllDayBottomSpacing);
    }

    private void FitAllDayViewport()
    {
        // Use the day's own header sizes so the shared row height cannot feed back into its limit.
        double availableHeight = Math.Max(0, Element.ActualHeight - DayHeader.DesiredSize.Height - _notice.DesiredSize.Height);
        double limit = AllDaySectionLimit(availableHeight);
        if (_compactHeight)
            limit = Math.Min(limit, availableHeight / 2);

        _allDay.MaxHeight = Math.Max(0, limit - _allDay.Margin.Bottom);
    }

    private void UpdateNoticePlacement()
    {
        bool hasNotice = _notice.Text.Length > 0;
        bool showInHeader = hasNotice && _statistics.IsCompact && _meetings.Count > 0;
        _notice.Visibility = hasNotice && !showInHeader ? Visibility.Visible : Visibility.Collapsed;
        _compactNotice.Visibility = showInHeader ? Visibility.Visible : Visibility.Collapsed;
        if (showInHeader)
        {
            _compactNotice.ToolTip = _notice.Text;
            AutomationProperties.SetName(_compactNotice, _notice.Text);
        }
    }

    public void UpdateTime(DateTime now)
    {
        _nowUtc = AgendaLayout.ToUtc(now);
        _statistics.UpdateTime(_nowUtc);
        var minute = _day.MinuteAt(_nowUtc);
        _line.Visibility = _isToday && minute >= 0 && minute < _day.DurationMinutes
            ? Visibility.Visible : Visibility.Collapsed;
        var local = now.Kind == DateTimeKind.Utc ? now.ToLocalTime() : now;
        _line.Move(minute * PixelsPerMinute, local.ToString("HH:mm", MainWindow.Russian));
        foreach (var card in _meetings)
            card.UpdateTime(_nowUtc);
    }

    public void RestoreScroll(double offset)
    {
        _initialScrollSet = true;
        QueueAfterLayout(() => _scroll.ScrollToVerticalOffset(offset));
    }

    internal void RestoreAllDayScroll(double offset) =>
        QueueAfterLayout(() => _allDayScroll.ScrollToVerticalOffset(offset));

    public void ScrollToCurrentTime()
    {
        if (!_isToday)
            return;

        _initialScrollSet = true;
        QueueAfterLayout(() =>
        {
            var now = _day.MinuteAt(_nowUtc) * PixelsPerMinute;
            if (!_showFullDay && (now < 0 || now >= _surface.Height))
            {
                _scroll.ScrollToTop();
                return;
            }

            var preferred = InitialOffset();
            if (_day.Blocks.FirstOrDefault() is { } first)
                preferred = Math.Min(preferred, Math.Floor(first.StartMinute / 60) * 60 * PixelsPerMinute);

            var viewport = _scroll.ViewportHeight;
            var earliest = Math.Max(0, now - viewport * 0.8);
            var latest = Math.Max(0, now - Math.Min(42, viewport * 0.2));
            _scroll.ScrollToVerticalOffset(Math.Clamp(preferred, earliest, latest));
        });
    }

    private void InitialScroll(object sender, RoutedEventArgs e)
    {
        Element.Loaded -= InitialScroll;
        if (_initialScrollSet)
            return;
        if (_isToday)
            ScrollToCurrentTime();
        else
            RestoreScroll(InitialOffset());
    }

    private double InitialOffset() => _showFullDay
        ? _day.MinuteAt(AgendaLayout.ToUtc(Date.AddHours(8))) * PixelsPerMinute : 0;

    private void QueueAfterLayout(Action action) => Element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (Element.IsLoaded)
            action();
    });

    private void UpdateScale()
    {
        _surface.Height = _day.DurationMinutes * PixelsPerMinute;
        _ruler.Ticks = _day.Ticks;
        _ruler.LunchBreak = _day.LunchBreak;
        _ruler.NonWorkingBands = _day.NonWorkingBands;
        _ruler.ShowLunchCaption = (_useNikaS || _highContrast) && _day.LunchBreak is { } lunch && LunchCaptionIsClear(lunch);
        _ruler.InvalidateVisual();
    }

    private bool LunchCaptionIsClear(AgendaTimelineBand lunch)
    {
        double center = (lunch.StartMinute + lunch.EndMinute) / 2;
        double margin = 9 / PixelsPerMinute;
        return !_day.Blocks.Any(block => block.StartMinute < center + margin &&
            Math.Max(block.EndMinute, block.StartMinute + InstantBlockHeight / PixelsPerMinute) > center - margin);
    }

    private TimelineMeeting AddMeeting(CalendarAppointment appointment, double height,
        Dictionary<CalendarAppointment, TimelineMeeting> reusableCards)
    {
        if (!reusableCards.Remove(appointment, out var card) || card.LayoutHeight != height)
        {
            card = new TimelineMeeting(appointment, FormatTime(appointment, Date), height, _actions, _menuPlaceholder,
                _useNikaS, _dark, _highContrast);
            card.GotKeyboardFocus += (_, _) => card.BringIntoView();
        }
        card.UpdateTime(_nowUtc);
        _meetings.Add(card);
        return card;
    }

    private void PlaceBlocks()
    {
        foreach (var (block, card) in _placements)
        {
            double columnWidth = _blocks.ActualWidth / block.ColumnCount;
            double gap = Math.Min(MaxMeetingGutter, columnWidth * 0.12);
            Canvas.SetLeft(card, columnWidth * block.Column + gap);
            card.Width = columnWidth - 2 * gap;
        }
    }

    private void OnNavigation(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || Keyboard.FocusedElement is not TimelineMeeting card)
            return;

        int index = _meetings.IndexOf(card);
        int next = index + (e.Key == Key.Up ? -1 : 1);
        if (index >= 0 && next >= 0 && next < _meetings.Count)
        {
            e.Handled = true;
            _meetings[next].Focus();
        }
    }

    private sealed class TimeRuler : FrameworkElement
    {
        private readonly bool _useNikaS;
        private readonly bool _dark;
        private readonly bool _highContrast;
        public IReadOnlyList<AgendaTimelineTick> Ticks { get; set; } = [];
        public AgendaTimelineBand? LunchBreak { get; set; }
        public IReadOnlyList<AgendaTimelineBand> NonWorkingBands { get; set; } = [];
        public bool ShowLunchCaption { get; set; }

        public TimeRuler(bool useNikaS, bool dark, bool highContrast)
        {
            _useNikaS = useNikaS;
            _dark = dark;
            _highContrast = highContrast;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double rulerWidth = Math.Min(ActualWidth, RulerWidth);
            double bandRight = Math.Max(rulerWidth, ActualWidth - BandRightInset);
            double gridInset = _useNikaS ? MaxMeetingGutter + NikaSMeetingCornerRadius + 1 : BandRightInset;
            double gridRight = Math.Max(rulerWidth, ActualWidth - gridInset);
            Brush major = _highContrast ? SystemColors.WindowTextBrush
                : _dark ? Dark.Border : _useNikaS ? AgendaNikaSColors.Border : MajorTick;
            Brush minor = _highContrast ? major : _dark ? Dark.MinorTick : _useNikaS ? NikaSMinorTick : MinorTick;
            Brush tickText = _highContrast ? major : _dark ? Dark.Ink : _useNikaS ? AgendaNikaSColors.Ink : Muted;
            Brush rulerPaper = _highContrast ? SystemColors.WindowBrush
                : _dark ? Dark.Surface : _useNikaS ? NikaSRulerPaper : Paper;
            Brush nonWorkingRuler = _dark ? Dark.NonWorkingRuler : NonWorkingRulerBackground;
            Brush nonWorkingSchedule = _dark ? Dark.NonWorkingSchedule : NonWorkingBackground;
            drawing.DrawRectangle(rulerPaper, null, new Rect(0, 0, rulerWidth, ActualHeight));
            foreach (var band in NonWorkingBands)
            {
                if (LunchBreak is { } breakBand)
                {
                    DrawBand(band.StartMinute, Math.Min(band.EndMinute, breakBand.StartMinute),
                        nonWorkingRuler, nonWorkingSchedule);
                    DrawBand(Math.Max(band.StartMinute, breakBand.EndMinute), band.EndMinute,
                        nonWorkingRuler, nonWorkingSchedule);
                }
                else
                {
                    DrawBand(band.StartMinute, band.EndMinute, nonWorkingRuler, nonWorkingSchedule);
                }
            }
            if (LunchBreak is { } lunch)
            {
                Brush lunchRuler = _dark ? Dark.LunchRuler : _useNikaS ? AgendaNikaSColors.LunchRuler : LunchRulerBackground;
                Brush lunchSchedule = _dark ? Dark.Lunch : _useNikaS ? AgendaNikaSColors.Lunch : LunchBackground;
                DrawBand(lunch.StartMinute, lunch.EndMinute, lunchRuler, lunchSchedule, lunchBand: true);
            }
            drawing.DrawRectangle(major, null, new Rect(RulerWidth - 1, 0, 1, ActualHeight));
            foreach (var tick in Ticks)
            {
                var y = tick.Minute * PixelsPerMinute;
                bool isMajor = tick.Label is not null;
                double left = isMajor ? (_useNikaS ? RulerWidth - 12 : 0) : RulerWidth - 8;
                bool withinLunch = _useNikaS && !isMajor && LunchBreak is { } interval &&
                    tick.Minute > interval.StartMinute && tick.Minute < interval.EndMinute;
                drawing.DrawRectangle(isMajor ? major : minor, null,
                    new Rect(left, y, Math.Max(0, (withinLunch ? rulerWidth : gridRight) - left), 1));
                if (tick.Label is { } label)
                {
                    var text = RulerText(this, label, tickText, emphasize: _useNikaS);
                    double labelX = _useNikaS ? RulerLabelX(text) : 5;
                    double labelY = _useNikaS ? Math.Max(0, y - text.Height / 2) : y + 2;
                    drawing.DrawText(text, new Point(labelX, labelY));
                }
            }
            if (ShowLunchCaption && LunchBreak is { } captionBand)
                DrawLunchCaption(drawing, captionBand, rulerWidth, bandRight);

            void DrawBand(double start, double end, Brush rulerBrush, Brush scheduleBrush, bool lunchBand = false)
            {
                if (end <= start)
                    return;

                double top = start * PixelsPerMinute;
                double height = (end - start) * PixelsPerMinute;
                if (_highContrast)
                {
                    var boundary = new Pen(SystemColors.WindowTextBrush, 1)
                    {
                        DashStyle = lunchBand ? DashStyles.Solid : DashStyles.Dot
                    };
                    drawing.DrawRectangle(null, boundary, new Rect(rulerWidth, top, bandRight - rulerWidth, height));
                    return;
                }
                drawing.DrawRectangle(rulerBrush, null, new Rect(0, top, rulerWidth, height));
                drawing.DrawRectangle(scheduleBrush, null, new Rect(rulerWidth, top, bandRight - rulerWidth, height));
            }
        }

        private void DrawLunchCaption(DrawingContext drawing, AgendaTimelineBand lunch, double left, double right)
        {
            var label = RulerText(this, "Обед", _highContrast ? SystemColors.WindowTextBrush
                : _dark ? Dark.Ink : AgendaNikaSColors.Ink);
            double height = (lunch.EndMinute - lunch.StartMinute) * PixelsPerMinute;
            if (height < label.Height + 4 || right - left < label.Width + 10)
                return;

            var center = (lunch.StartMinute + lunch.EndMinute) / 2 * PixelsPerMinute;
            drawing.DrawText(label, new Point((left + right - label.Width) / 2, center - label.Height / 2));
        }
    }

    private sealed class CurrentTimeLine : FrameworkElement
    {
        private readonly bool _useNikaS;
        private readonly bool _dark;
        private readonly bool _highContrast;
        private double _y;
        private string _label = string.Empty;

        public CurrentTimeLine(bool useNikaS, bool dark, bool highContrast)
        {
            _useNikaS = useNikaS;
            _dark = dark;
            _highContrast = highContrast;
            IsHitTestVisible = false;
        }

        public void Move(double y, string label)
        {
            if (_y == y && _label == label)
                return;
            _y = y;
            _label = label;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var label = RulerText(this, _label, _highContrast ? SystemColors.HighlightTextBrush
                : _dark ? Dark.Canvas : Brushes.White, emphasize: _useNikaS);
            var y = Math.Clamp(_y - 8, 0, Math.Max(0, ActualHeight - 16));
            Brush marker = _highContrast ? SystemColors.HighlightBrush
                : _dark ? Dark.NowMarker(_useNikaS) : _useNikaS ? AgendaNikaSColors.Now : Accent;
            double radius = _useNikaS ? 6 : 3;
            drawing.DrawRectangle(marker, null,
                new Rect(RulerWidth - 2, _y, Math.Max(0, ActualWidth - RulerWidth + 2), _useNikaS ? 1 : 1.5));
            drawing.DrawRoundedRectangle(marker, null, new Rect(3, y, RulerWidth - 6, 16), radius, radius);
            double labelX = _useNikaS ? RulerLabelX(label) : (RulerWidth - label.Width) / 2;
            drawing.DrawText(label, new Point(labelX, y + (16 - label.Height) / 2));
        }
    }

    private static readonly Typeface RulerTypeface = new("Segoe UI");
    private static readonly Typeface EmphasizedRulerTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal,
        FontWeights.SemiBold, FontStretches.Normal);

    private static FormattedText RulerText(Visual visual, string text, Brush ink, bool emphasize = false) => new(
        text, MainWindow.Russian, FlowDirection.LeftToRight, emphasize ? EmphasizedRulerTypeface : RulerTypeface, 11, ink,
        VisualTreeHelper.GetDpi(visual).PixelsPerDip);

    private static double RulerLabelX(FormattedText label) => Math.Max(2, RulerLabelRight - label.Width);

    private sealed class TimelineMeeting : Button
    {
        private readonly Border _card;
        private readonly Rectangle _stripe;
        private readonly TextBlock _title;
        private readonly TextBlock? _time;
        private readonly MeetingLocationLine? _location;
        private readonly Brush _fill;
        private readonly Brush _stroke;
        private readonly bool _hasCategory;
        private readonly bool _useNikaS;
        private readonly bool _dark;
        private readonly bool _highContrast;
        private readonly MeetingCardActions _actions;
        private readonly Uri? _link;
        private readonly ContextMenu _menuPlaceholder;
        private bool _active;
        private bool _elapsed;

        public CalendarAppointment Appointment { get; }
        public double LayoutHeight { get; }

        public TimelineMeeting(CalendarAppointment appointment, string time, double height, MeetingCardActions actions,
            ContextMenu menuPlaceholder, bool useNikaS, bool dark, bool highContrast)
        {
            Appointment = appointment;
            LayoutHeight = height;
            _actions = actions;
            _useNikaS = useNikaS;
            _dark = dark;
            _highContrast = highContrast;
            _link = appointment.GetMeetingLink();
            _menuPlaceholder = menuPlaceholder;
            if (appointment.IsAllDay && _link is not null)
                height = Math.Max(height, MinimumMeetingLinkHeight);

            Height = height;
            Cursor = Cursors.Hand;
            ClipToBounds = true;
            FocusVisualStyle = null;
            string subject = MeetingSubject(appointment);
            string location = MeetingLocation(appointment);
            ToolTip = MeetingToolTip(subject, time, location);
            AutomationProperties.SetName(this, $"{time}, {subject}");
            AutomationProperties.SetHelpText(this, "Enter — открыть встречу в Outlook. Shift+F10 — меню встречи");

            uint? category = appointment.IsPrivate ? null : appointment.CategoryColor;
            _hasCategory = category.HasValue;
            if (dark)
            {
                _stroke = category is { } rgb ? Dark.CategoryStripe(rgb) : Dark.HoverBorder;
                _fill = height < 4 ? _stroke : category is { } color ? Dark.CategoryFill(color) : Dark.Card;
            }
            else
            {
                _stroke = category is { } rgb ? Color(0xFF000000 | (rgb & 0x00FFFFFF))
                    : _useNikaS ? AgendaNikaSColors.Border : MajorTick;
                _fill = height < 4 ? _stroke
                    : category is { } color ? Color(0xFF000000 | (Tint((color >> 16) & 0xFF) << 16)
                        | (Tint((color >> 8) & 0xFF) << 8) | Tint(color & 0xFF))
                    : _useNikaS ? AgendaNikaSColors.Surface : Brushes.White;
            }

            _title = Text(subject, 12, Ink);
            _title.FontWeight = FontWeights.SemiBold;
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            var lines = new StackPanel();
            lines.Children.Add(_title);
            bool showLink = _link is not null && CanShowMeetingLink(height);
            bool compactLink = showLink && height < 53;
            if (!appointment.IsAllDay && height >= 34 && !compactLink)
            {
                _time = Text(time, 11, Muted);
                if (_useNikaS)
                {
                    _time.TextTrimming = TextTrimming.CharacterEllipsis;
                    Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
                }
                lines.Children.Add(_time);
            }
            if (showLink || (!string.IsNullOrWhiteSpace(location) && height >= 53))
            {
                _location = new MeetingLocationLine(actions.OpenLink);
                _location.SetLocation(location, _link, _link is null ? null : actions.LinkLabel(_link));
                if (compactLink)
                {
                    _title.LineHeight = _location.LineHeight = CompactMeetingLineHeight;
                    _title.LineStackingStrategy = _location.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                }
                lines.Children.Add(_location);
            }
            ContextMenu = _menuPlaceholder;
            double topMargin = height >= 20 ? 2 : 0;
            if (compactLink)
                topMargin = 1;
            lines.Margin = new Thickness(4, topMargin, 2, 0);
            lines.Visibility = height >= 15 ? Visibility.Visible : Visibility.Collapsed;

            _stripe = new Rectangle { Width = 3 };
            DockPanel.SetDock(_stripe, Dock.Left);
            var body = new DockPanel { ClipToBounds = true };
            body.Children.Add(_stripe);
            body.Children.Add(lines);
            _card = new Border
            {
                Child = body,
                BorderThickness = new Thickness(height < 4 ? 0 : 1),
                CornerRadius = new CornerRadius(_useNikaS ? Math.Min(NikaSMeetingCornerRadius, height / 3)
                    : MeetingCornerRadius),
                SnapsToDevicePixels = true
            };
            Content = _card;
            Template = new ControlTemplate(typeof(Button))
            {
                VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
            };
            Click += async (_, _) => await actions.Open(Appointment);
            MouseEnter += (_, _) => Paint();
            MouseLeave += (_, _) => Paint();
            IsKeyboardFocusWithinChanged += (_, _) => Paint();
            Paint();
        }

        internal void RefreshConferenceLabel()
        {
            if (_link is not null) _location?.UpdateConferenceLabel(_actions.LinkLabel(_link));
            if (!ReferenceEquals(ContextMenu, _menuPlaceholder))
                _actions.RefreshConferenceMenu(ContextMenu, _link);
        }

        public void UpdateTime(DateTime nowUtc)
        {
            bool elapsed = AgendaLayout.HasEnded(Appointment, nowUtc);
            bool active = !elapsed && !Appointment.IsAllDay && AgendaLayout.StartUtc(Appointment) <= nowUtc;
            if (_active != active || _elapsed != elapsed)
            {
                _active = active;
                _elapsed = elapsed;
                Paint();
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (_location?.IsLinkInput(e.OriginalSource) == true)
                return;

            e.Handled = true;
            Focus();
            if (e.ClickCount == 2)
                OnClick();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_location?.IsLinkInput(e.OriginalSource) == true)
                return;

            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    OnClick();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnContextMenuOpening(ContextMenuEventArgs e)
        {
            // WPF can position a replacement menu automatically when the card already has a menu.
            if (ReferenceEquals(ContextMenu, _menuPlaceholder))
                ContextMenu = _actions.CreateMenu(Appointment, _link);

            base.OnContextMenuOpening(e);
        }

        private void Paint()
        {
            if (_highContrast)
            {
                bool selected = IsKeyboardFocusWithin || IsMouseOver || _active;
                var ink = selected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush;
                _card.Background = selected ? SystemColors.HighlightBrush : SystemColors.WindowBrush;
                _card.BorderBrush = selected && !IsKeyboardFocusWithin ? SystemColors.HighlightBrush : ink;
                _stripe.Fill = ink;
                _title.Foreground = ink;
                if (_time is not null)
                    _time.Foreground = ink;
                _location?.UpdateForeground(ink, ink);
                return;
            }
            if (_dark)
            {
                PaintDark();
                return;
            }
            var elapsedFill = Height < 4 ? ElapsedStripe
                : IsMouseOver ? ElapsedHoverBackground : ElapsedBackground;
            if (_useNikaS)
            {
                var activeStripe = _hasCategory ? _stroke : NikaSActiveStripe;
                _card.Background = _elapsed ? elapsedFill : _hasCategory ? _fill
                    : _active ? NikaSActiveFill : IsMouseOver ? NikaSHover : _fill;
                _card.BorderBrush = IsKeyboardFocusWithin ? Accent : _elapsed ? ElapsedBorder
                    : _active || IsMouseOver ? activeStripe : AgendaNikaSColors.Border;
                _stripe.Fill = _elapsed ? ElapsedStripe : _active ? activeStripe : _stroke;
            }
            else
            {
                _card.Background = _elapsed ? elapsedFill
                    : IsMouseOver ? HoverBackground : _active ? ActiveBackground : _fill;
                _card.BorderBrush = IsKeyboardFocusWithin || _active ? Accent : _elapsed ? ElapsedBorder : _stroke;
                _stripe.Fill = _elapsed ? ElapsedStripe : _stroke;
            }
            _title.Foreground = _elapsed ? ElapsedText : _useNikaS ? AgendaNikaSColors.Ink : Ink;
            var detailsText = _elapsed ? ElapsedText : _useNikaS ? AgendaNikaSColors.Secondary : Muted;
            if (_time is not null)
                _time.Foreground = detailsText;
            _location?.UpdateForeground(detailsText, _elapsed ? ElapsedText : Accent, primaryAction: _useNikaS && _active);
        }

        private void PaintDark()
        {
            var stripe = _elapsed ? Dark.ElapsedStripe : _active && !_hasCategory ? Dark.Accent : _stroke;
            var fill = _elapsed ? Dark.ElapsedFill(IsMouseOver) : _useNikaS && _hasCategory ? _fill
                : _active ? Dark.Active : IsMouseOver ? Dark.Hover : _fill;
            _card.Background = Height < 4 ? (IsKeyboardFocusWithin ? Dark.Focus : stripe) : fill;
            _card.BorderBrush = Dark.CardBorder(IsKeyboardFocusWithin, _elapsed, _active, IsMouseOver);
            _stripe.Fill = stripe;
            _title.Foreground = _elapsed ? Dark.ElapsedInk : Dark.Ink;
            var detailsText = _elapsed ? Dark.ElapsedInk : Dark.Secondary;
            if (_time is not null)
                _time.Foreground = detailsText;
            _location?.UpdateForeground(detailsText, _elapsed ? Dark.ElapsedInk : Dark.Accent,
                primaryAction: _useNikaS && _active);
        }

        private static uint Tint(uint channel) => (channel * 28 + 255 * 72) / 100;
    }
}
