using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dark = OutlookAgenda.AgendaCalendarDarkPalette;

namespace OutlookAgenda;

internal sealed class MeetingReminderCard : Border
{
    private static readonly Brush HeaderFill = AgendaDayView.Color(0xFFFFE9A8);
    private static readonly Brush ActionBorder = AgendaDayView.Color(0xFFD7A62B);

    private readonly Border _header = new() { CornerRadius = new CornerRadius(7, 7, 0, 0) };
    private readonly TextBlock _caption = Label("Напоминание о встрече", 12, FontWeights.SemiBold);
    private readonly TextBlock _time = Label("", 13, FontWeights.SemiBold);
    private readonly TextBlock _countdown = Label("", 13, FontWeights.SemiBold);
    private readonly TextBlock _subject = Label("", 16, FontWeights.SemiBold);
    private readonly TextBlock _location = Label("", 13, FontWeights.Normal);
    private readonly TextBlock _attendeeNames = Label("", 13, FontWeights.Normal);
    private readonly Button _dismiss = new()
    {
        Content = "Закрыть", Padding = new Thickness(12, 6, 12, 6), MinHeight = 32
    };
    private readonly Button _join = new()
    {
        Content = "Открыть ВКС", FontWeight = FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 6, 12, 6), MinHeight = 32
    };
    private Uri? _link;
    internal Func<Uri, string>? ConferenceLabel { get; init; }

    internal MeetingReminderCard(CalendarAppointment appointment, bool dark, bool highContrast,
        Action<Uri> openLink)
    {
        Appointment = appointment;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        AutomationProperties.SetName(_dismiss, "Закрыть");
        _dismiss.Click += (_, _) => DismissRequested?.Invoke(this, EventArgs.Empty);
        _join.Click += (_, _) =>
        {
            if (_link is { } link)
                openLink(link);
        };
        ToolTipService.SetShowOnDisabled(_join, true);
        _join.MaxWidth = 300;
        var joinText = new FrameworkElementFactory(typeof(TextBlock));
        joinText.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        joinText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        _join.ContentTemplate = new DataTemplate { VisualTree = joinText };

        _caption.Margin = new Thickness(14, 9, 14, 9);
        _header.Child = _caption;

        _time.Margin = _countdown.Margin = new Thickness(0, 0, 0, 3);
        _location.Margin = _attendeeNames.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(_subject, AutomationLiveSetting.Polite);
        var body = new StackPanel
        {
            Margin = new Thickness(14, 10, 14, 12),
            Children = { _time, _countdown, _subject, _location, _attendeeNames }
        };
        var bodyScroll = new ScrollViewer
        {
            Content = body, MaxHeight = 234, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        bodyScroll.PreviewMouseWheel += (_, e) =>
        {
            if (e.Delta > 0 ? bodyScroll.VerticalOffset > 0 : bodyScroll.VerticalOffset < bodyScroll.ScrollableHeight)
                return;
            e.Handled = true;
            RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        };

        _dismiss.Margin = new Thickness(0, 0, 8, 0);
        var footer = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 5, 14, 13),
            Children = { _dismiss, _join }
        };
        DockPanel.SetDock(_header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Child = new DockPanel { Children = { _header, footer, bodyScroll } };
        UpdateContent(appointment);
        ApplyPalette(dark, highContrast);
    }

    internal event EventHandler? DismissRequested;

    internal CalendarAppointment Appointment { get; private set; }

    internal void UpdateAppointment(CalendarAppointment appointment, bool dark, bool highContrast)
    {
        if (!ReferenceEquals(Appointment, appointment))
        {
            Appointment = appointment;
            UpdateContent(appointment);
        }
        ApplyPalette(dark, highContrast);
    }

    private void UpdateContent(CalendarAppointment appointment)
    {
        var subject = appointment.IsPrivate ? "Частная встреча" : appointment.Subject.Trim();
        _subject.Text = string.IsNullOrEmpty(subject) ? "Встреча без темы" : subject;
        _subject.ToolTip = _subject.Text;
        AutomationProperties.SetHelpText(_dismiss, _subject.Text);

        var location = appointment.IsPrivate ? "" : appointment.Location.Trim();
        _location.Visibility = string.IsNullOrEmpty(location) ? Visibility.Collapsed : Visibility.Visible;
        _location.Text = $"Место: {location}";
        _location.ToolTip = location;

        IReadOnlyList<string> attendees = appointment.IsPrivate ? [] : appointment.Attendees;
        _attendeeNames.Visibility = attendees.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _attendeeNames.Text = attendees.Count == 0 ? "" : $"Участники: {string.Join(", ", attendees)}";

        _link = appointment.GetMeetingLink();
        _join.IsEnabled = _link is not null;
        string joinHelp = _link?.IdnHost ?? "Ссылка на ВКС не указана";
        _join.ToolTip = joinHelp;
        AutomationProperties.SetHelpText(_join, joinHelp);
        RefreshConferenceLabel();
    }

    internal void RefreshConferenceLabel()
    {
        string label = _link is null ? "Открыть ВКС" : ConferenceLabel?.Invoke(_link) ?? "Открыть ВКС";
        _join.Content = label;
        AutomationProperties.SetName(_join, label);
        _join.ToolTip = _link is null ? "Ссылка на ВКС не указана" :
            label == "Открыть ВКС" ? _link.IdnHost : $"{label}\n{_link.IdnHost}";
    }

    internal void UpdateCountdown(DateTime nowUtc)
    {
        var appointment = Appointment;
        var startUtc = AgendaLayout.StartUtc(appointment);
        var endUtc = AgendaLayout.EndUtc(appointment);
        var start = startUtc.ToLocalTime();
        var end = endUtc.ToLocalTime();
        string startFormat = start.Date == nowUtc.ToLocalTime().Date ? "HH:mm" : "dd.MM HH:mm";
        string endFormat = start.Date == end.Date ? "HH:mm" : "dd.MM HH:mm";
        _time.Text = $"{start.ToString(startFormat, CultureInfo.InvariantCulture)}–{end.ToString(endFormat, CultureInfo.InvariantCulture)}";

        var remaining = startUtc - nowUtc;
        if (remaining <= TimeSpan.Zero)
        {
            _countdown.Text = endUtc > nowUtc ? "Идёт встреча" : "Встреча завершилась";
            return;
        }

        var clock = TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
        string display = clock.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)clock.TotalHours}:{clock.Minutes:00}:{clock.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{clock.Minutes}:{clock.Seconds:00}");
        _countdown.Text = $"До начала: {display}";
    }

    internal void FocusDismiss() => _dismiss.Focus();

    internal void Announce()
    {
        FrameworkElementAutomationPeer.CreatePeerForElement(_subject)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ApplyPalette(bool dark, bool highContrast)
    {
        var ink = highContrast ? SystemColors.WindowTextBrush : dark ? Dark.Ink : AgendaNikaSColors.Ink;
        var secondary = highContrast ? ink : dark ? Dark.Secondary : AgendaNikaSColors.Secondary;
        var headerInk = highContrast ? SystemColors.HighlightTextBrush : AgendaNikaSColors.Ink;
        var headerFill = highContrast ? SystemColors.HighlightBrush : HeaderFill;
        Background = highContrast ? SystemColors.WindowBrush : dark ? Dark.Card : Brushes.White;
        BorderBrush = highContrast ? ink : dark ? Dark.Border : AgendaNikaSColors.Border;
        _header.Background = headerFill;
        _caption.Foreground = headerInk;
        _time.Foreground = secondary;
        _countdown.Foreground = ink;
        _subject.Foreground = ink;
        _location.Foreground = secondary;
        _attendeeNames.Foreground = secondary;

        _dismiss.Foreground = highContrast ? SystemColors.ControlTextBrush : ink;
        _dismiss.Background = highContrast ? SystemColors.ControlBrush : dark ? Dark.Hover : Brushes.White;
        _dismiss.BorderBrush = BorderBrush;
        _join.Foreground = highContrast ? SystemColors.HighlightTextBrush : headerInk;
        _join.Background = highContrast ? SystemColors.HighlightBrush : AgendaNikaSColors.Action;
        _join.BorderBrush = highContrast ? SystemColors.WindowTextBrush : ActionBorder;
    }

    private static TextBlock Label(string text, double size, FontWeight weight) => new()
    {
        Text = text, FontSize = size, FontWeight = weight,
        TextWrapping = TextWrapping.Wrap, LineHeight = size + 5,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight
    };
}
