using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dark = OutlookAgenda.AgendaCalendarDarkPalette;

namespace OutlookAgenda;

internal sealed class AgendaStatisticsPresenter(DateTime date, AgendaAppearance appearance, bool dark, bool highContrast)
{
    internal const double CompactDayHeight = 100;
    private const double CompactDayWidth = 290;

    private static readonly Brush ClassicMuted = AgendaDayView.Color(0xFF49647A);
    private static readonly Brush ClassicInk = AgendaDayView.Color(0xFF192F40);
    private static readonly Brush Conflict = AgendaDayView.Color(0xFF8F3519);

    private AgendaDayStatistics? _statistics;
    private DateTime _nowUtc;
    private bool _hasData;
    private bool _isComplete;
    private (int? Total, int? Remaining, int? Conflicts, bool IsComplete)? _displayed;

    public AgendaStatisticsPresenter(DateTime date, AgendaAppearance appearance = AgendaAppearance.Classic)
        : this(date, appearance, dark: false, highContrast: false)
    {
    }

    public TextBlock Row { get; } = CreateText(compact: false, appearance, dark, highContrast);
    public TextBlock Compact { get; } = CreateText(compact: true, appearance, dark, highContrast);
    public bool IsCompact => Compact.Visibility == Visibility.Visible;

    public void SetAppointments(IReadOnlyList<CalendarAppointment> appointments, DateTime nowUtc)
    {
        _statistics = new AgendaDayStatistics(appointments, date);
        UpdateTime(nowUtc);
    }

    public void SetAvailability(bool hasData, bool isComplete)
    {
        _hasData = hasData;
        _isComplete = isComplete;
        UpdateTime(_nowUtc);
    }

    public void UpdateLayout(Size availableSize)
    {
        bool compact = availableSize.Height < CompactDayHeight ||
            (appearance == AgendaAppearance.NikaS && availableSize.Width < CompactDayWidth);
        Row.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Compact.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    public void UpdateTime(DateTime nowUtc)
    {
        _nowUtc = nowUtc;
        var statistics = _hasData ? _statistics : null;
        var figures = (Total: statistics?.Total, Remaining: statistics?.RemainingAt(nowUtc),
            Conflicts: statistics?.Conflicts, IsComplete: _isComplete);
        if (_displayed == figures)
            return;

        _displayed = figures;
        var total = Format(figures.Total);
        var remaining = Format(figures.Remaining);
        var conflicts = Format(figures.Conflicts);
        var name = $"Всего {total}. Осталось {remaining}. Конфликты {conflicts}.";
        var details = name + "\nОсталось — встречи, которые ещё не закончились." +
            "\nКонфликты — интервалы с двумя и более одновременными встречами.";
        if (statistics is null)
            details += "\nДанные дня пока недоступны.";
        else if (!_isComplete)
            details += "\nПриблизительный итог по доступным данным календаря.";

        Write(Row, "Всего", "Осталось", "Конфликты");
        Write(Compact, "Вс.", "Ост.", "К.");

        string Format(int? value) => value is { } count
            ? $"{(_isComplete ? "" : "≈")}{count.ToString(MainWindow.Russian)}"
            : "—";

        void Write(TextBlock element, string totalLabel, string remainingLabel, string conflictsLabel)
        {
            var ink = highContrast ? SystemColors.WindowTextBrush
                : dark ? Dark.Ink : appearance == AgendaAppearance.NikaS ? AgendaNikaSColors.Ink : ClassicInk;
            var conflictInk = highContrast ? ink : dark ? Dark.Conflict : Conflict;
            element.Inlines.Clear();
            element.Inlines.Add(new Run($"{totalLabel} "));
            element.Inlines.Add(Value(total, ink));
            element.Inlines.Add(new Run($" · {remainingLabel} "));
            element.Inlines.Add(Value(remaining, ink));
            element.Inlines.Add(new Run($" · {conflictsLabel} "));
            element.Inlines.Add(Value(conflicts, figures.Conflicts > 0 ? conflictInk : element.Foreground));
            element.ToolTip = details;
            AutomationProperties.SetName(element, name);
        }
    }

    private static Run Value(string value, Brush brush) => new(value)
    {
        Foreground = brush,
        FontWeight = FontWeights.SemiBold
    };

    private static TextBlock CreateText(bool compact, AgendaAppearance appearance, bool dark, bool highContrast)
    {
        bool nikaS = appearance == AgendaAppearance.NikaS;
        var text = AgendaDayView.Text(string.Empty, compact ? 10 : 12,
            highContrast ? SystemColors.WindowTextBrush
                : dark ? Dark.Secondary : nikaS ? AgendaNikaSColors.Secondary : ClassicMuted);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        if (compact)
        {
            text.Margin = nikaS ? new Thickness(6, 0, 0, 0) : new Thickness(4, 0, 4, 0);
            text.HorizontalAlignment = nikaS ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            text.Visibility = Visibility.Collapsed;
        }
        else
        {
            text.Margin = nikaS ? new Thickness(0, 3, 0, 0) : new Thickness(0, 0, 0, 5);
            if (!nikaS)
                text.Padding = new Thickness(5, 0, 5, 0);
        }
        if (nikaS)
            Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(text, compact ? "AgendaDayStatisticsCompact" : "AgendaDayStatistics");
        return text;
    }
}
