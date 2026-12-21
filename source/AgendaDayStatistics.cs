namespace OutlookAgenda;

internal sealed class AgendaDayStatistics
{
    private readonly DateTime[] _endsUtc;

    public AgendaDayStatistics(IReadOnlyList<CalendarAppointment> appointments, DateTime date, TimeZoneInfo? zone = null)
    {
        var (dayStart, dayEnd) = AgendaLayout.DayBoundsUtc(date, zone);
        var startsUtc = new List<DateTime>();
        var endsUtc = new List<DateTime>();
        foreach (var appointment in appointments)
        {
            if (appointment.IsAllDay)
                continue;

            var start = AgendaLayout.StartUtc(appointment);
            var end = AgendaLayout.EndUtc(appointment);
            start = start < dayStart ? dayStart : start;
            end = end > dayEnd ? dayEnd : end;
            if (start >= end)
                continue;

            startsUtc.Add(start);
            endsUtc.Add(end);
        }

        startsUtc.Sort();
        endsUtc.Sort();
        _endsUtc = endsUtc.ToArray();
        Conflicts = CountConflicts(startsUtc, _endsUtc);
    }

    public int Total => _endsUtc.Length;
    public int Conflicts { get; }

    public int RemainingAt(DateTime nowUtc)
    {
        var first = 0;
        var last = _endsUtc.Length;
        while (first < last)
        {
            var middle = first + (last - first) / 2;
            if (_endsUtc[middle] <= nowUtc)
                first = middle + 1;
            else
                last = middle;
        }

        return _endsUtc.Length - first;
    }

    private static int CountConflicts(List<DateTime> startsUtc, DateTime[] endsUtc)
    {
        var conflicts = 0;
        var startIndex = 0;
        var endIndex = 0;
        var active = 0;
        while (startIndex < startsUtc.Count)
        {
            var start = startsUtc[startIndex];
            var end = endsUtc[endIndex];
            var boundary = start < end ? start : end;
            var previouslyActive = active;

            // Apply all changes at the same instant before deciding whether a conflict starts.
            while (startIndex < startsUtc.Count && startsUtc[startIndex] == boundary)
            {
                startIndex++;
                active++;
            }
            while (endIndex < endsUtc.Length && endsUtc[endIndex] == boundary)
            {
                endIndex++;
                active--;
            }

            if (previouslyActive < 2 && active >= 2)
                conflicts++;
        }

        return conflicts;
    }
}
