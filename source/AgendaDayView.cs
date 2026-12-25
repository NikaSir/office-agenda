using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dark = OutlookAgenda.AgendaCalendarDarkPalette;

namespace OutlookAgenda;

internal interface IAgendaDayView
{
    DateTime Date { get; }
    FrameworkElement Element { get; }
    FrameworkElement DayHeader { get; }
    double ScrollOffset { get; }
    void Populate(IReadOnlyList<CalendarAppointment> appointments, string emptyMessage);
    void RefreshConferenceLabels();
    void SetStatisticsAvailability(bool hasData, bool isComplete);
    void UpdateTime(DateTime now);
    void RestoreScroll(double offset);
    void ScrollToCurrentTime();
}

internal sealed class AgendaDayView : IAgendaDayView
{
    private static readonly Brush Muted = Color(0xFF49647A);
    private static readonly Brush Accent = Color(0xFF176997);
    private static readonly Brush NormalText = Color(0xFF192F40);
    internal static readonly Brush ElapsedText = Color(0xFF424242);
    private static readonly Brush CardBackground = Color(0xFAFFFFFF);
    internal static readonly Brush ElapsedBackground = Color(0xFFEEEEEE);
    internal static readonly Brush ElapsedHoverBackground = Color(0xFFE2E2E2);
    internal static readonly Brush ElapsedBorder = Color(0xFFB4B4B4);
    internal static readonly Brush ElapsedStripe = Color(0xFF858585);
    private static readonly Brush HoverBackground = Color(0xFFECF7FC);
    private static readonly Brush ActiveBackground = Color(0xFFE0F3FB);
    private static readonly Brush CardBorder = Color(0xFFB7CFDF);
    private static readonly Brush ActiveBorder = Color(0xFF6DADC9);
    private static readonly Brush HeaderBackground = Color(0xFFF1F7FB);
    private static readonly Brush LabelBackground = Color(0xEAF3F8FC);

    private readonly MeetingCardActions _actions;
    private readonly bool _isToday;
    private readonly bool _nikaS;
    private readonly bool _dark;
    private readonly bool _highContrast;
    private readonly DayList _list;
    private readonly AgendaStatisticsPresenter _statistics;
    private readonly DayRow _marker = new();
    private ObservableCollection<DayRow> _rows = [];
    private IReadOnlyList<CalendarAppointment> _timedAppointments = [];
    private int _allDayCount;
    private int _markerIndex;
    private DateTime _nowUtc = DateTime.UtcNow;
    private string _markerText = string.Empty;

    public DateTime Date { get; }
    public FrameworkElement Element { get; }
    public FrameworkElement DayHeader { get; }
    public double ScrollOffset => _list.Viewport?.VerticalOffset ?? 0;
    internal CalendarAppointment? SelectedAppointment => (_list.SelectedItem as DayRow)?.Appointment;

    public AgendaDayView(DateTime date, DateTime firstDay, MeetingCardActions actions)
        : this(date, firstDay, actions, AgendaAppearance.Classic)
    {
    }

    public AgendaDayView(DateTime date, DateTime firstDay, MeetingCardActions actions, AgendaAppearance appearance)
        : this(date, firstDay, actions, appearance, dark: false)
    {
    }

    public AgendaDayView(DateTime date, DateTime firstDay, MeetingCardActions actions, AgendaAppearance appearance, bool dark)
        : this(date, firstDay, actions, appearance, dark, highContrast: false)
    {
    }

    public AgendaDayView(DateTime date, DateTime firstDay, MeetingCardActions actions, AgendaAppearance appearance,
        bool dark, bool highContrast)
    {
        Date = date.Date;
        _isToday = Date == firstDay;
        _nikaS = appearance == AgendaAppearance.NikaS;
        _dark = dark;
        _highContrast = highContrast;
        _actions = actions;

        _statistics = new AgendaStatisticsPresenter(Date, appearance, dark, highContrast);
        DayHeader = CreateDayHeader(Date, firstDay, _statistics, out string dayName, appearance: appearance, dark: dark,
            highContrast: highContrast);
        _list = new DayList(this);
        _list.ItemsSource = _rows;
        AutomationProperties.SetName(_list, dayName);

        var body = new DockPanel();
        DockPanel.SetDock(DayHeader, Dock.Top);
        body.Children.Add(DayHeader);
        body.Children.Add(_list);
        body.SizeChanged += (_, e) => _statistics.UpdateLayout(e.NewSize);

        Element = body;
    }

    internal static Border CreateDayHeader(DateTime date, DateTime firstDay, AgendaStatisticsPresenter statistics,
        out string dayName, FrameworkElement? indicator = null, AgendaAppearance appearance = AgendaAppearance.Classic,
        bool dark = false, bool highContrast = false)
    {
        bool isToday = date == firstDay;
        string weekday = MainWindow.Russian.TextInfo.ToTitleCase(date.ToString("dddd", MainWindow.Russian));
        var title = isToday ? "Сегодня" : date == firstDay.AddDays(1) ? "Завтра"
            : weekday;
        var dateText = date.ToString("d MMMM", MainWindow.Russian);
        dayName = $"{title}, {dateText}";
        if (appearance == AgendaAppearance.NikaS)
        {
            string shortDate = date.ToString("dd.MM", MainWindow.Russian);
            return CreateNikaSDayHeader($"{weekday}, {dateText}", $"{title}, {shortDate}", dayName, statistics,
                indicator, dark, highContrast);
        }

        var header = new Grid { Margin = new Thickness(5, 2, 5, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleLabel = Text(title, 15, highContrast ? SystemColors.WindowTextBrush
            : isToday ? (dark ? Dark.Accent : Accent) : (dark ? Dark.Ink : NormalText));
        titleLabel.FontWeight = FontWeights.SemiBold;
        header.Children.Add(titleLabel);

        Grid.SetColumn(statistics.Compact, 1);
        header.Children.Add(statistics.Compact);
        if (indicator is not null)
        {
            Grid.SetColumn(indicator, 2);
            header.Children.Add(indicator);
        }

        var dateLabel = Text(dateText, 12, highContrast ? SystemColors.WindowTextBrush : dark ? Dark.Secondary : Muted);
        dateLabel.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(dateLabel, 3);
        header.Children.Add(dateLabel);

        var heading = new StackPanel();
        heading.Children.Add(header);
        heading.Children.Add(statistics.Row);
        return new Border
        {
            Background = highContrast ? SystemColors.WindowBrush : dark ? Dark.Surface : HeaderBackground,
            CornerRadius = new CornerRadius(6),
            Child = heading
        };
    }

    private static Border CreateNikaSDayHeader(string fullDate, string shortDate, string dayName,
        AgendaStatisticsPresenter statistics, FrameworkElement? indicator, bool dark, bool highContrast)
    {
        var heading = new Grid { Margin = new Thickness(8, 3, 8, 4) };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        heading.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var ink = highContrast ? SystemColors.WindowTextBrush : dark ? Dark.Ink : AgendaNikaSColors.Ink;
        var dateTitle = DateHeading(fullDate, 17, statistics.Row, ink);
        Grid.SetColumnSpan(dateTitle, 3);
        heading.Children.Add(dateTitle);

        var compactTitle = DateHeading(shortDate, 13, statistics.Compact, ink);
        AutomationProperties.SetName(compactTitle, dayName);
        heading.Children.Add(compactTitle);
        Grid.SetColumn(statistics.Compact, 1);
        heading.Children.Add(statistics.Compact);

        if (indicator is not null)
        {
            Grid.SetColumn(indicator, 2);
            heading.Children.Add(indicator);
        }

        Grid.SetRow(statistics.Row, 1);
        Grid.SetColumnSpan(statistics.Row, 3);
        heading.Children.Add(statistics.Row);

        return new Border
        {
            Background = highContrast ? SystemColors.WindowBrush : dark ? Dark.Surface : AgendaNikaSColors.Surface,
            CornerRadius = new CornerRadius(10),
            Child = heading
        };

        static TextBlock DateHeading(string text, double size, TextBlock visibilitySource, Brush ink)
        {
            var label = Text(text, size, ink);
            label.FontWeight = FontWeights.SemiBold;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SetBinding(UIElement.VisibilityProperty,
                new Binding(nameof(UIElement.Visibility)) { Source = visibilitySource });
            return label;
        }
    }

    public void RefreshConferenceLabels()
    {
        for (int i = 0; i < _list.Items.Count; i++)
            if (_list.ItemContainerGenerator.ContainerFromIndex(i) is RowContainer row)
                row.RefreshConferenceLabel();
    }

    public void Populate(IReadOnlyList<CalendarAppointment> appointments, string emptyMessage)
    {
        _statistics.SetAppointments(appointments, _nowUtc);
        var offset = ScrollOffset;
        var focusedRow = Keyboard.FocusedElement as RowContainer;
        var hadKeyboardFocus = _list.IsKeyboardFocusWithin;
        var selected = (hadKeyboardFocus ? focusedRow?.Row?.Appointment : null)
            ?? SelectedAppointment;

        _allDayCount = appointments.Count(appointment => appointment.IsAllDay);
        _timedAppointments = appointments.Where(appointment => !appointment.IsAllDay).ToArray();
        var rows = new ObservableCollection<DayRow>(appointments.Select(appointment => new DayRow(appointment)));
        if (appointments.Count == 0)
            rows.Add(new DayRow(message: emptyMessage));
        if (_isToday)
        {
            SetMarkerText(_nowUtc);
            _markerIndex = MarkerIndex();
            rows.Insert(_markerIndex, _marker);
        }

        _rows = rows;
        _list.ItemsSource = rows;
        var matchingRow = selected is null ? null : SelectOccurrence(selected);

        if (offset > 0)
            RestoreScroll(offset);
        if (hadKeyboardFocus && matchingRow is not null)
        {
            QueueAfterLayout(() =>
            {
                if (!CanRestoreFocus(focusedRow))
                    return;

                _list.ScrollIntoView(matchingRow);
                QueueAfterLayout(() =>
                {
                    if (CanRestoreFocus(focusedRow))
                        (_list.ItemContainerGenerator.ContainerFromItem(matchingRow) as RowContainer)?.Focus();
                });
            });
        }
    }

    public void SetStatisticsAvailability(bool hasData, bool isComplete) =>
        _statistics.SetAvailability(hasData, isComplete);

    public void UpdateTime(DateTime now)
    {
        _nowUtc = AgendaLayout.ToUtc(now);
        _statistics.UpdateTime(_nowUtc);
        if (_isToday && _rows.Count > 0)
        {
            SetMarkerText(now);
            var next = MarkerIndex();
            if (_markerIndex != next)
            {
                _rows.Move(_markerIndex, next);
                _markerIndex = next;
            }
        }

        _list.UpdateRows();
    }

    public void RestoreScroll(double offset) =>
        QueueAfterLayout(() => _list.Viewport?.ScrollToVerticalOffset(offset), allowRowChanges: true);

    internal void RestoreSelection(CalendarAppointment appointment) => SelectOccurrence(appointment);

    public void ScrollToCurrentTime()
    {
        if (!_isToday || _rows.Count == 0)
            return;

        QueueAfterLayout(() =>
        {
            _list.ScrollIntoView(_marker);
            QueueAfterLayout(() =>
            {
                if (_list.Viewport is not { } viewport ||
                    _list.ItemContainerGenerator.ContainerFromItem(_marker) is not RowContainer marker)
                    return;

                var position = marker.TranslatePoint(new Point(), viewport).Y;
                if (position > viewport.ViewportHeight * 0.65)
                    viewport.ScrollToVerticalOffset(viewport.VerticalOffset + position - viewport.ViewportHeight * 0.35);
            });
        });
    }

    private void QueueAfterLayout(Action action, bool allowRowChanges = false)
    {
        var rows = _rows;
        _list.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (Element.IsLoaded && (allowRowChanges || ReferenceEquals(rows, _rows)))
                action();
        });
    }

    private bool CanRestoreFocus(RowContainer? previous) => _list.IsKeyboardFocusWithin
        || Keyboard.FocusedElement is null || ReferenceEquals(Keyboard.FocusedElement, previous);

    private DayRow? SelectOccurrence(CalendarAppointment appointment)
    {
        var row = _rows.FirstOrDefault(entry =>
            entry.Appointment is { } candidate && AgendaLayout.SameOccurrence(appointment, candidate));
        if (row is not null)
            _list.SelectedItem = row;
        return row;
    }

    private void SetMarkerText(DateTime now)
    {
        var local = now.Kind == DateTimeKind.Utc ? now.ToLocalTime() : now;
        _markerText = $"Сейчас {local.ToString("HH:mm", MainWindow.Russian)}";
    }

    private int MarkerIndex() => _allDayCount + AgendaLayout.CurrentTimeIndex(_timedAppointments, _nowUtc);

    internal static string FormatTime(CalendarAppointment appointment, DateTime date)
    {
        if (appointment.IsAllDay)
            return "Весь день";

        var (start, end) = AgendaLayout.DisplayInterval(appointment, date);
        var startText = start.ToString("HH:mm", MainWindow.Russian);
        var endText = end.Date > date ? "24:00" : end.ToString("HH:mm", MainWindow.Russian);
        DateTime startUtc = AgendaLayout.StartUtc(appointment);
        DateTime endUtc = AgendaLayout.EndUtc(appointment);
        if (startUtc == endUtc)
            return startText;

        if (end <= start && end.Date == date)
        {
            // In a repeated hour the second wall-clock time may be earlier.
            var (dayStart, _) = AgendaLayout.DayBoundsUtc(date);
            startText = new DateTimeOffset(startUtc < dayStart ? dayStart : startUtc)
                .ToLocalTime().ToString("HH:mm (zzz)", MainWindow.Russian);
            endText = new DateTimeOffset(endUtc).ToLocalTime().ToString("HH:mm (zzz)", MainWindow.Russian);
        }
        return $"{startText}–{endText}";
    }

    internal static string MeetingSubject(CalendarAppointment appointment) =>
        appointment.IsPrivate ? "Частная встреча" : appointment.Subject;

    internal static string MeetingLocation(CalendarAppointment appointment) =>
        appointment.IsPrivate ? string.Empty : appointment.Location;

    internal static string MeetingToolTip(string subject, string time, string location)
    {
        var lines = new List<string> { subject, time };
        if (!string.IsNullOrWhiteSpace(location))
            lines.Add(location);
        lines.Add("Двойной щелчок открывает встречу в Outlook");
        return string.Join(Environment.NewLine, lines);
    }

    internal static TextBlock Text(string text, double size, Brush color) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color
    };

    internal static Brush Color(uint argb)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    private sealed class DayRow(CalendarAppointment? appointment = null, string? message = null)
    {
        public CalendarAppointment? Appointment { get; } = appointment;
        public string? Message { get; } = message;
        public string Subject { get; } = appointment is null ? "" : MeetingSubject(appointment);
        public string Location { get; } = appointment is null ? "" : MeetingLocation(appointment);
        public override string ToString() => Appointment is null ? Message ?? "Текущее время" : Subject;
    }

    private sealed class DayList : ListBox
    {
        private const string ScrollPart = "PART_ScrollViewer";
        private readonly AgendaDayView _view;
        private readonly HashSet<RowContainer> _visibleContainers = [];

        public DayList(AgendaDayView view)
        {
            _view = view;
            var scroll = new FrameworkElementFactory(typeof(ScrollViewer), ScrollPart);
            scroll.SetValue(FocusableProperty, false);
            scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            scroll.SetValue(ScrollViewer.PanningModeProperty, PanningMode.VerticalOnly);
            scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            Template = new ControlTemplate(typeof(ListBox)) { VisualTree = scroll };
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            VirtualizingPanel.SetIsVirtualizing(this, true);
            VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        }

        public ScrollViewer? Viewport { get; private set; }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            Viewport = GetTemplateChild(ScrollPart) as ScrollViewer;
        }

        protected override DependencyObject GetContainerForItemOverride() => new RowContainer(_view);

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            base.PrepareContainerForItemOverride(element, item);
            var container = (RowContainer)element;
            container.Bind((DayRow)item);
            _visibleContainers.Add(container);
        }

        protected override void ClearContainerForItemOverride(DependencyObject element, object item)
        {
            var container = (RowContainer)element;
            _visibleContainers.Remove(container);
            container.Clear();
            base.ClearContainerForItemOverride(element, item);
        }

        public void UpdateRows()
        {
            foreach (var container in _visibleContainers)
                container.UpdateAppearance();
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new DayAutomationPeer(this);

        private sealed class DayAutomationPeer(DayList owner) : ListBoxAutomationPeer(owner)
        {
            protected override ItemAutomationPeer CreateItemAutomationPeer(object item) =>
                item is DayRow { Appointment: { } appointment } row
                    ? new MeetingAutomationPeer(row, this, owner, appointment)
                    : base.CreateItemAutomationPeer(item);
        }

        private sealed class MeetingAutomationPeer(DayRow row, DayAutomationPeer parent,
            DayList owner, CalendarAppointment appointment) : ListBoxItemAutomationPeer(row, parent), IInvokeProvider
        {
            public override object GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

            void IInvokeProvider.Invoke()
            {
                if (!IsEnabled())
                    throw new ElementNotEnabledException();

                owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (owner.Items.Contains(row))
                        _ = owner._view._actions.Open(appointment);
                });
            }
        }
    }

    private sealed class RowContainer : ListBoxItem
    {
        private readonly AgendaDayView _view;
        private MeetingCard? _card;
        private Border? _marker;
        private TextBlock? _markerTime;
        private Border? _messageSurface;
        private TextBlock? _message;

        public RowContainer(AgendaDayView view)
        {
            _view = view;
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            Template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = presenter };
            FocusVisualStyle = null;
            IsKeyboardFocusWithinChanged += (_, _) => UpdateAppearance();
        }

        public DayRow? Row { get; private set; }

        internal void RefreshConferenceLabel()
        {
            var link = Row?.Appointment?.GetMeetingLink();
            if (link is not null) _card?.Location.UpdateConferenceLabel(_view._actions.LinkLabel(link));
            _view._actions.RefreshConferenceMenu(ContextMenu, link);
        }

        public void Bind(DayRow row)
        {
            Row = row;
            bool isMeeting = row.Appointment is not null;
            Focusable = isMeeting;
            IsTabStop = isMeeting;
            IsHitTestVisible = isMeeting;
            Cursor = isMeeting ? Cursors.Hand : null;

            if (row.Appointment is { } appointment)
            {
                _card ??= new MeetingCard(_view._actions.OpenLink, _view._nikaS, _view._dark);
                string time = FormatTime(appointment, _view.Date);
                _card.Time.Text = time;
                _card.Subject.Text = row.Subject;
                _card.SetCategory(appointment.IsPrivate ? null : appointment.CategoryColor);
                var link = appointment.GetMeetingLink();
                _card.Location.SetLocation(row.Location, link, link is null ? null : _view._actions.LinkLabel(link));
                ContextMenu = _view._actions.CreateMenu(appointment, link);
                Content = _card.Surface;

                ToolTip = MeetingToolTip(row.Subject, time, row.Location);
                AutomationProperties.SetName(this, $"{time}, {row.Subject}");
                AutomationProperties.SetHelpText(this, "Enter — открыть встречу в Outlook. Shift+F10 — меню встречи");
            }
            else if (ReferenceEquals(row, _view._marker))
            {
                _marker ??= CreateMarker(out _markerTime, _view._nikaS, _view._dark, _view._highContrast);
                Content = _marker;
            }
            else
            {
                if (_message is null)
                {
                    _message = Text("", 12, _view._highContrast ? SystemColors.WindowTextBrush
                        : _view._dark ? Dark.Secondary : _view._nikaS ? AgendaNikaSColors.Secondary : Muted);
                    _message.TextWrapping = TextWrapping.Wrap;
                    _messageSurface = new Border
                    {
                        Background = _view._highContrast ? SystemColors.WindowBrush
                            : _view._dark ? Dark.Surface : _view._nikaS ? AgendaNikaSColors.Surface : LabelBackground,
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(5, 3, 5, 3),
                        Margin = new Thickness(0, 3, 0, 5),
                        Child = _message
                    };
                }
                _message.Text = row.Message;
                Content = _messageSurface;
                AutomationProperties.SetName(this, row.Message);
            }

            UpdateAppearance();
        }

        public void Clear()
        {
            if (ContextMenu is { IsOpen: true } menu)
                menu.IsOpen = false;
            ContextMenu = null;
            Row = null;
            Content = null;
            _card?.Location.SetLocation(string.Empty, null);
            ToolTip = null;
            ClearValue(AutomationProperties.NameProperty);
            ClearValue(AutomationProperties.HelpTextProperty);
        }

        public void UpdateAppearance()
        {
            if (Row?.Appointment is { } appointment && _card is { } card)
            {
                bool nikaS = _view._nikaS;
                bool elapsed = AgendaLayout.HasEnded(appointment, _view._nowUtc);
                bool active = !elapsed && !appointment.IsAllDay && AgendaLayout.StartUtc(appointment) <= _view._nowUtc;
                card.Active.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                if (_view._highContrast)
                {
                    bool selected = IsKeyboardFocusWithin || IsMouseOver || active || IsSelected;
                    var ink = selected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush;
                    card.Surface.Background = selected ? SystemColors.HighlightBrush : SystemColors.WindowBrush;
                    card.Surface.BorderBrush = selected && !IsKeyboardFocusWithin ? SystemColors.HighlightBrush : ink;
                    card.Subject.Foreground = card.Time.Foreground = card.Active.Foreground = ink;
                    card.Location.UpdateForeground(ink, ink);
                    card.UpdateCategoryMark(elapsed, ink);
                    return;
                }
                if (_view._dark)
                {
                    card.Surface.Background = elapsed ? Dark.ElapsedFill(IsMouseOver)
                        : active ? (nikaS ? card.CategoryBackground ?? Dark.Active : Dark.Active)
                        : IsMouseOver ? Dark.Hover : card.CategoryBackground ?? Dark.Card;
                    card.Surface.BorderBrush = Dark.CardBorder(IsKeyboardFocusWithin, elapsed, active, IsMouseOver);
                    card.Subject.Foreground = elapsed ? Dark.ElapsedInk : Dark.Ink;
                    var details = elapsed ? Dark.ElapsedInk : Dark.Secondary;
                    card.Time.Foreground = details;
                    card.Location.UpdateForeground(details, elapsed ? Dark.ElapsedInk : Dark.Accent,
                        primaryAction: nikaS && active);
                    card.UpdateCategoryMark(elapsed);
                    return;
                }
                card.Surface.Background = elapsed ? (IsMouseOver ? ElapsedHoverBackground : ElapsedBackground)
                    : active ? (nikaS ? card.CategoryBackground ?? ActiveBackground : ActiveBackground)
                    : IsMouseOver ? HoverBackground
                    : card.CategoryBackground ?? (nikaS ? AgendaNikaSColors.Surface : CardBackground);
                card.Surface.BorderBrush = IsKeyboardFocusWithin ? Accent
                    : elapsed ? ElapsedBorder : active ? ActiveBorder : nikaS ? AgendaNikaSColors.Border : CardBorder;
                card.Subject.Foreground = elapsed ? ElapsedText : nikaS ? AgendaNikaSColors.Ink : NormalText;
                var detailsText = elapsed ? ElapsedText : nikaS ? AgendaNikaSColors.Secondary : Muted;
                card.Time.Foreground = detailsText;
                card.Location.UpdateForeground(detailsText, elapsed ? ElapsedText : Accent, primaryAction: nikaS && active);
                card.UpdateCategoryMark(elapsed);
            }
            else if (ReferenceEquals(Row, _view._marker) && _markerTime is not null)
            {
                _markerTime.Text = _view._markerText;
                AutomationProperties.SetName(this, _markerTime.Text);
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            UpdateAppearance();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            UpdateAppearance();
        }

        protected override async void OnMouseDoubleClick(MouseButtonEventArgs e)
        {
            if (_card?.Location.IsLinkInput(e.OriginalSource) == true)
                return;

            if (e.ChangedButton == MouseButton.Left && Row?.Appointment is { } appointment)
            {
                e.Handled = true;
                await _view._actions.Open(appointment);
                return;
            }
            base.OnMouseDoubleClick(e);
        }

        protected override async void OnKeyDown(KeyEventArgs e)
        {
            if (_card?.Location.IsLinkInput(e.OriginalSource) == true)
                return;

            if ((e.Key is Key.Enter or Key.Space) && Row?.Appointment is { } appointment)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    await _view._actions.Open(appointment);
                return;
            }
            base.OnKeyDown(e);
        }

        private static Border CreateMarker(out TextBlock time, bool nikaS, bool dark, bool highContrast)
        {
            var ink = highContrast ? SystemColors.WindowTextBrush
                : dark ? Dark.NowMarker(nikaS) : nikaS ? AgendaNikaSColors.Now : Accent;
            var marker = new Grid();
            marker.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            marker.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            marker.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            marker.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = ink });

            var line = new Rectangle { Height = 1, Fill = ink, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(line, 1);
            marker.Children.Add(line);

            time = Text("", 11, ink);
            time.FontWeight = FontWeights.SemiBold;
            time.Margin = new Thickness(7, 0, 0, 0);
            Grid.SetColumn(time, 2);
            marker.Children.Add(time);
            return new Border
            {
                Background = highContrast ? SystemColors.WindowBrush
                    : dark ? Dark.Surface : nikaS ? AgendaNikaSColors.Surface : LabelBackground,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0, 3, 0, 6),
                Child = marker
            };
        }
    }

    private sealed class MeetingCard
    {
        private readonly Rectangle _categoryMark = new()
        {
            Width = 4,
            RadiusX = 2,
            RadiusY = 2,
            Margin = new Thickness(0, 0, 8, 0),
            Visibility = Visibility.Collapsed
        };
        private uint? _categoryColor;
        private Brush? _categoryBrush;
        private readonly bool _dark;
        public Border Surface { get; }
        public Brush? CategoryBackground { get; private set; }
        public TextBlock Time { get; } = Text("", 11, Muted);
        public TextBlock Subject { get; } = Text("", 13, NormalText);
        public MeetingLocationLine Location { get; }
        public TextBlock Active { get; } = Text("Идёт", 11, Accent);

        public MeetingCard(Action<Uri> openLink, bool nikaS, bool dark)
        {
            _dark = dark;
            Time.FontWeight = FontWeights.SemiBold;
            Active.FontWeight = FontWeights.SemiBold;
            if (dark)
                Active.Foreground = Dark.Accent;
            Subject.FontWeight = FontWeights.SemiBold;
            Subject.Margin = new Thickness(0, 4, 0, 0);
            Subject.TextWrapping = TextWrapping.Wrap;
            Subject.TextTrimming = TextTrimming.CharacterEllipsis;
            Subject.MaxHeight = 38;
            if (nikaS)
            {
                Time.FontSize = 12;
                Time.TextTrimming = TextTrimming.CharacterEllipsis;
                Typography.SetNumeralAlignment(Time, FontNumeralAlignment.Tabular);
                Active.Margin = new Thickness(6, 0, 0, 0);
                Subject.FontSize = 14;
                Subject.Margin = new Thickness(0, 2, 0, 0);
                Subject.MaxHeight = 40;
            }
            Location = new MeetingLocationLine(openLink) { Margin = new Thickness(0, 3, 0, 0) };

            var topLine = new DockPanel();
            DockPanel.SetDock(Active, Dock.Right);
            topLine.Children.Add(Active);
            topLine.Children.Add(Time);

            var content = new StackPanel();
            content.Children.Add(topLine);
            content.Children.Add(Subject);
            content.Children.Add(Location);

            var cardBody = new DockPanel();
            DockPanel.SetDock(_categoryMark, Dock.Left);
            cardBody.Children.Add(_categoryMark);
            cardBody.Children.Add(content);

            Surface = new Border
            {
                Child = cardBody,
                CornerRadius = new CornerRadius(nikaS ? 10 : 8),
                Padding = nikaS ? new Thickness(9, 6, 9, 6) : new Thickness(11, 8, 11, 8),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 5)
            };
        }

        public void SetCategory(uint? color)
        {
            if (_categoryColor == color)
                return;

            _categoryColor = color;
            if (color is not { } rgb)
            {
                _categoryMark.Visibility = Visibility.Collapsed;
                _categoryBrush = null;
                CategoryBackground = null;
                return;
            }

            _categoryBrush = _dark ? Dark.CategoryStripe(rgb) : Color(0xFF000000 | (rgb & 0x00FFFFFF));
            _categoryMark.Visibility = Visibility.Visible;
            CategoryBackground = _dark ? Dark.CategoryFill(rgb) : Color(0xFF000000 | (Tint((rgb >> 16) & 0xFF) << 16)
                | (Tint((rgb >> 8) & 0xFF) << 8) | Tint(rgb & 0xFF));
        }

        public void UpdateCategoryMark(bool elapsed, Brush? contrastInk = null) =>
            _categoryMark.Fill = contrastInk ?? (elapsed ? (_dark ? Dark.ElapsedStripe : ElapsedStripe) : _categoryBrush);

        private static uint Tint(uint channel) => (channel * 12 + 255 * 88) / 100;
    }
}

internal static class AgendaNikaSColors
{
    internal static readonly Color CanvasColor = Color.FromRgb(0xF3, 0xF4, 0xF6);
    internal static readonly Brush Surface = Brushes.White;
    internal static readonly Brush Border = AgendaDayView.Color(0xFFD1D5DB);
    internal static readonly Brush Ink = AgendaDayView.Color(0xFF20262E);
    internal static readonly Brush Secondary = AgendaDayView.Color(0xFF505B69);
    internal static readonly Brush Now = AgendaDayView.Color(0xFFB91C1C);
    internal static readonly Brush Action = AgendaDayView.Color(0xFFF5C443);
    internal static readonly Brush Lunch = AgendaDayView.Color(0xFFFFF1D6);
    internal static readonly Brush LunchRuler = AgendaDayView.Color(0xFFFFE6B8);
}
