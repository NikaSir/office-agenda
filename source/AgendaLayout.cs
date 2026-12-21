using System;
using System.Collections.Generic;
using System.Linq;

namespace OutlookAgenda;

public static class AgendaLayout
{
    public const double MinimumColumnWidth = 260;
    public const double ColumnGap = 12;

    public static int ColumnsForWidth(double contentWidth)
    {
        if (contentWidth >= 3 * MinimumColumnWidth + 2 * ColumnGap)
        {
            return 3;
        }

        if (contentWidth >= 2 * MinimumColumnWidth + ColumnGap)
        {
            return 2;
        }

        return 1;
    }

    public static IReadOnlyList<CalendarAppointment> ForDay(
        IReadOnlyList<CalendarAppointment> appointments, DateTime date, TimeZoneInfo? zone = null)
    {
        DateTime day = date.Date;
        var (start, end) = DayBoundsUtc(day, zone);
        if (start >= end)
            return [];

        return appointments
            .Select(item => (Appointment: item, Start: StartUtc(item), End: EndUtc(item)))
            .Where(item => item.Appointment.IsAllDay
                ? item.Appointment.Start.Date <= day && item.Appointment.End.Date > day
                : Overlaps(item.Start, item.End, start, end))
            .OrderByDescending(item => item.Appointment.IsAllDay)
            .ThenBy(item => item.Start)
            .ThenBy(item => item.End)
            .ThenBy(item => item.Appointment.StoreId, StringComparer.Ordinal)
            .ThenBy(item => item.Appointment.EntryId, StringComparer.Ordinal)
            .ThenBy(item => item.Appointment.Subject, StringComparer.Ordinal)
            .ThenBy(item => item.Appointment.Location, StringComparer.Ordinal)
            .Select(item => item.Appointment)
            .ToArray();
    }

    // The timed rows retain the chronological order returned by ForDay.
    public static int CurrentTimeIndex(IReadOnlyList<CalendarAppointment> timedAppointments, DateTime now)
    {
        DateTime nowUtc = ToUtc(now);
        int first = 0;
        int last = timedAppointments.Count;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (StartUtc(timedAppointments[middle]) <= nowUtc)
                first = middle + 1;
            else
                last = middle;
        }

        return first;
    }

    internal static bool SameOccurrence(CalendarAppointment first, CalendarAppointment second)
    {
        if (!string.Equals(first.StoreId, second.StoreId, StringComparison.OrdinalIgnoreCase))
            return false;

        bool sameEntry = first.EntryId.Length > 0 &&
            string.Equals(first.EntryId, second.EntryId, StringComparison.OrdinalIgnoreCase);
        if (!first.IsRecurring && !second.IsRecurring && sameEntry)
            return true;

        bool sameGlobalId = first.GlobalId.Length > 0 &&
            string.Equals(first.GlobalId, second.GlobalId, StringComparison.OrdinalIgnoreCase);
        return first == second || ((sameEntry || sameGlobalId) && StartUtc(first) == StartUtc(second));
    }

    public static (DateTime Start, DateTime End) DisplayInterval(
        CalendarAppointment appointment, DateTime day, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var (dayStart, dayEnd) = DayBoundsUtc(day, zone);
        DateTime start = StartUtc(appointment);
        DateTime end = EndUtc(appointment);
        start = TimeZoneInfo.ConvertTimeFromUtc(start < dayStart ? dayStart : start, zone);
        end = end >= dayEnd ? day.Date.AddDays(1) : TimeZoneInfo.ConvertTimeFromUtc(end, zone);
        return (start, end);
    }

    internal static DateTime StartUtc(CalendarAppointment appointment) => ToUtcInstant(appointment.StartUtc);

    internal static DateTime EndUtc(CalendarAppointment appointment) => ToUtcInstant(appointment.EndUtc);

    internal static bool HasEnded(CalendarAppointment appointment, DateTime nowUtc) =>
        EndUtc(appointment) <= nowUtc;

    internal static DateTime NextTransitionUtc(CalendarAppointment appointment, DateTime afterUtc)
    {
        var start = StartUtc(appointment);
        if (!appointment.IsAllDay && start > afterUtc)
            return start;

        var end = EndUtc(appointment);
        return end > afterUtc ? end : DateTime.MaxValue;
    }

    internal static (DateTime Start, DateTime End) DayBoundsUtc(DateTime date, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        return (WallTimeToUtc(date.Date, zone), WallTimeToUtc(date.Date.AddDays(1), zone));
    }

    internal static DateTime ToUtc(DateTime time, TimeZoneInfo? zone = null)
    {
        if (time.Kind == DateTimeKind.Utc)
            return time;
        if (time.Kind == DateTimeKind.Local && zone is null)
            return time.ToUniversalTime();

        return WallTimeToUtc(time, zone ?? TimeZoneInfo.Local);
    }

    private static DateTime ToUtcInstant(DateTime value) => value.Kind == DateTimeKind.Local
        ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    internal static bool Overlaps(DateTime start, DateTime end, DateTime rangeStart, DateTime rangeEnd)
    {
        if (start == end)
            return start >= rangeStart && start < rangeEnd;

        return end > start && start < rangeEnd && end > rangeStart;
    }

    internal static DateTime WallTimeToUtc(DateTime time, TimeZoneInfo zone, bool useLastOccurrence = false)
    {
        time = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        if (!zone.IsInvalidTime(time))
        {
            DateTime utc;
            if (zone.IsAmbiguousTime(time))
            {
                // Take the first instant by default, including for a repeated midnight.
                var offsets = zone.GetAmbiguousTimeOffsets(time);
                var offset = useLastOccurrence ? offsets.Min() : offsets.Max();
                utc = new DateTimeOffset(time, offset).UtcDateTime;
            }
            else
            {
                utc = TimeZoneInfo.ConvertTimeToUtc(time, zone);
            }
            if (TimeZoneInfo.ConvertTimeFromUtc(utc, zone) == time)
                return utc;
        }

        // A forward change can skip midnight or an entire date. Search the real timeline
        // for the first instant after the gap, including nonstandard historical changes.
        const long searchSpan = 2 * TimeSpan.TicksPerDay;
        long first = Math.Max(DateTime.MinValue.Ticks, time.Ticks - searchSpan);
        long last = Math.Min(DateTime.MaxValue.Ticks, time.Ticks + searchSpan);
        while (first < last)
        {
            long middle = first + (last - first) / 2;
            if (TimeZoneInfo.ConvertTimeFromUtc(new DateTime(middle, DateTimeKind.Utc), zone) >= time)
                last = middle;
            else
                first = middle + 1;
        }
        return new DateTime(first, DateTimeKind.Utc);
    }
}
