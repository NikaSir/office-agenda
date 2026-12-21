using System.Globalization;

namespace OutlookAgenda;

internal sealed record AgendaTimelineTick(double Minute, string? Label);

internal readonly record struct AgendaTimelineBand(double StartMinute, double EndMinute);

internal sealed record AgendaTimelineBlock(
    CalendarAppointment Appointment, double StartMinute, double EndMinute, int Column, int ColumnCount);

internal sealed record AgendaTimelineDay(
    DateTime StartUtc, DateTime EndUtc, IReadOnlyList<AgendaTimelineTick> Ticks,
    IReadOnlyList<AgendaTimelineBlock> Blocks, int HiddenAppointments = 0, AgendaTimelineBand? LunchBreak = null)
{
    public IReadOnlyList<AgendaTimelineBand> NonWorkingBands { get; init; } = [];

    public double DurationMinutes => MinuteAt(EndUtc);

    public double MinuteAt(DateTime utc) => (utc - StartUtc).TotalMinutes;
}

internal static class AgendaTimelineLayout
{
    internal const double PixelsPerMinute = 1.1;
    internal const double CompactMeetingLineHeight = 14;
    internal const double MinimumMeetingLinkHeight = 2 * CompactMeetingLineHeight + 4;
    private const double MaximumAllDaySectionHeight = 81;

    internal static bool CanShowMeetingLink(double cardHeight) => cardHeight >= MinimumMeetingLinkHeight;

    // At small panel heights reserve enough of the day for the independent timed scroll view.
    internal static double AllDaySectionLimit(double availableHeight) =>
        Math.Min(MaximumAllDaySectionHeight, availableHeight * 0.58);

    internal static AgendaTimelineDay Build(
        IReadOnlyList<CalendarAppointment> appointments, DateTime date, TimeZoneInfo? zone = null,
        AgendaWorkHours? workHours = null, AgendaLunchBreak? lunchBreak = null, bool showFullDay = false) =>
        BuildForDay(AgendaLayout.ForDay(appointments, date, zone), date, zone, workHours, lunchBreak, showFullDay);

    // The day snapshot supplies meetings in AgendaLayout.ForDay order.
    internal static AgendaTimelineDay BuildForDay(
        IReadOnlyList<CalendarAppointment> orderedDayAppointments, DateTime date, TimeZoneInfo? zone = null,
        AgendaWorkHours? workHours = null, AgendaLunchBreak? lunchBreak = null, bool showFullDay = false)
    {
        zone ??= TimeZoneInfo.Local;
        var localDate = DateOnly.FromDateTime(date);
        var (scaleStart, scaleEnd) = AgendaLayout.DayBoundsUtc(date, zone);
        IReadOnlyList<AgendaTimelineBand> nonWorkingBands = [];
        if (workHours is { IsValid: true } hours && scaleEnd > scaleStart)
        {
            var (workStart, workEnd) = ClipToScale(localDate, hours.Start, hours.End, zone, scaleStart, scaleEnd);
            if (showFullDay)
                nonWorkingBands = GetNonWorkingBands(scaleStart, scaleEnd, workStart, workEnd);
            else
                (scaleStart, scaleEnd) = (workStart, workEnd);
        }
        if (scaleEnd <= scaleStart)
        {
            return new AgendaTimelineDay(scaleStart, scaleStart, [], []);
        }

        AgendaTimelineBand? lunchBand = null;
        if (lunchBreak is { IsValid: true } lunch)
        {
            var (start, end) = ClipToScale(localDate, lunch.Start, lunch.End, zone, scaleStart, scaleEnd);
            if (start < end)
                lunchBand = new AgendaTimelineBand((start - scaleStart).TotalMinutes, (end - scaleStart).TotalMinutes);
        }

        var ticks = new List<AgendaTimelineTick>();
        var firstTick = scaleStart;
        if (workHours is not null && !showFullDay)
        {
            var startTime = TimeZoneInfo.ConvertTimeFromUtc(scaleStart, zone);
            long halfHourTicks = TimeSpan.FromMinutes(30).Ticks;
            long remainder = startTime.TimeOfDay.Ticks % halfHourTicks;
            if (remainder != 0)
            {
                ticks.Add(new AgendaTimelineTick(0, startTime.ToString("HH:mm", CultureInfo.InvariantCulture)));
                firstTick = firstTick.AddTicks(halfHourTicks - remainder);
            }
        }
        for (var tick = firstTick; tick < scaleEnd; tick = tick.AddMinutes(30))
        {
            var localTime = TimeZoneInfo.ConvertTimeFromUtc(tick, zone);
            string? label = localTime.Minute == 0 || tick == scaleStart
                ? localTime.ToString("HH:mm", CultureInfo.InvariantCulture)
                : null;
            ticks.Add(new AgendaTimelineTick((tick - scaleStart).TotalMinutes, label));
        }

        var blocks = new List<AgendaTimelineBlock>();
        var occupiedColumns = new PriorityQueue<int, DateTime>();
        var availableColumns = new PriorityQueue<int, int>();
        var columnCount = 0;
        var clusterStart = 0;
        var hiddenAppointments = 0;

        foreach (var appointment in orderedDayAppointments)
        {
            if (appointment.IsAllDay)
            {
                continue;
            }

            var start = AgendaLayout.StartUtc(appointment);
            var end = AgendaLayout.EndUtc(appointment);
            if (!AgendaLayout.Overlaps(start, end, scaleStart, scaleEnd))
            {
                hiddenAppointments++;
                continue;
            }
            start = start < scaleStart ? scaleStart : start;
            end = end > scaleEnd ? scaleEnd : end;

            while (occupiedColumns.TryPeek(out var expiredColumn, out var expires) && expires <= start)
            {
                occupiedColumns.Dequeue();
                availableColumns.Enqueue(expiredColumn, expiredColumn);
            }

            if (occupiedColumns.Count == 0 && blocks.Count > clusterStart)
            {
                SetColumnCount(blocks, clusterStart, columnCount);
                availableColumns.Clear();
                clusterStart = blocks.Count;
                columnCount = 0;
            }

            var column = availableColumns.TryDequeue(out var availableColumn, out _)
                ? availableColumn
                : columnCount++;

            // A zero-duration meeting occupies its instant for collision detection only.
            occupiedColumns.Enqueue(column, end == start ? end.AddTicks(1) : end);
            blocks.Add(new AgendaTimelineBlock(appointment, (start - scaleStart).TotalMinutes,
                (end - scaleStart).TotalMinutes, column, 1));
        }

        SetColumnCount(blocks, clusterStart, columnCount);
        return new AgendaTimelineDay(scaleStart, scaleEnd, ticks, blocks, hiddenAppointments, lunchBand)
        {
            NonWorkingBands = nonWorkingBands
        };
    }

    private static IReadOnlyList<AgendaTimelineBand> GetNonWorkingBands(DateTime scaleStart, DateTime scaleEnd,
        DateTime workStart, DateTime workEnd)
    {
        double duration = (scaleEnd - scaleStart).TotalMinutes;
        if (workStart >= workEnd)
            return [new(0, duration)];

        var bands = new List<AgendaTimelineBand>(2);
        if (scaleStart < workStart)
            bands.Add(new(0, (workStart - scaleStart).TotalMinutes));
        if (workEnd < scaleEnd)
            bands.Add(new((workEnd - scaleStart).TotalMinutes, duration));
        return bands;
    }

    private static (DateTime Start, DateTime End) ClipToScale(DateOnly date, TimeOnly start, TimeOnly end,
        TimeZoneInfo zone, DateTime scaleStart, DateTime scaleEnd)
    {
        // Keep the interval continuous through a clock rollback.
        var opening = AgendaLayout.WallTimeToUtc(date.ToDateTime(start), zone);
        var closing = AgendaLayout.WallTimeToUtc(date.ToDateTime(end), zone, useLastOccurrence: true);
        return (opening < scaleStart ? scaleStart : opening, closing > scaleEnd ? scaleEnd : closing);
    }

    private static void SetColumnCount(List<AgendaTimelineBlock> blocks, int startIndex, int columnCount)
    {
        for (var index = startIndex; index < blocks.Count; index++)
        {
            blocks[index] = blocks[index] with { ColumnCount = columnCount };
        }
    }
}
