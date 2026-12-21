namespace OutlookAgenda;

internal static class AgendaCalendarScale
{
    internal const int Default = 100;
    internal static IReadOnlyList<int> Percentages { get; } = [80, 90, 100, 110, 125, 150];

    internal static int Normalize(int percent) => Percentages.Contains(percent) ? percent : Default;
}
