using System.Globalization;

namespace OutlookAgenda;

internal enum TrayMeetingStatus
{
    Unknown,
    Free,
    Upcoming,
    Busy
}

internal static class TrayMeetingAvailability
{
    internal static readonly TimeSpan NoticePeriod = TimeSpan.FromMinutes(15);

    internal static CalendarDay? FreshDay(CalendarDay? day, DateTime nowUtc, TimeSpan maximumAge, bool readIsSlow, bool failed) =>
        !failed && day is { IsPartial: false, LastCompleteReadAt: { } readAt } &&
            readAt <= nowUtc && nowUtc - readAt <= maximumAge ? day : null;

    internal static (TrayMeetingStatus Status, DateTime NextCheckUtc) Evaluate(
        CalendarDay? day, DateTime nowUtc, CalendarDay? nextDay = null, DateTime? dayEndUtc = null)
    {
        var result = EvaluateDetails(day, nowUtc, nextDay, dayEndUtc);
        return (result.Status, result.NextCheckUtc);
    }

    // Keep the actual meeting boundary separate from the next evaluation time (e.g. midnight).
    private static (TrayMeetingStatus Status, DateTime NextCheckUtc, DateTime MeetingBoundaryUtc) EvaluateDetails(
        CalendarDay? day, DateTime nowUtc, CalendarDay? nextDay, DateTime? dayEndUtc)
    {
        if (day is not { IsPartial: false, LastCompleteReadAt: not null })
            return (TrayMeetingStatus.Unknown, DateTime.MaxValue, DateTime.MaxValue);

        var nextStartUtc = DateTime.MaxValue;
        var activeEndUtc = DateTime.MaxValue;
        FindBoundaries(day, nowUtc, ref nextStartUtc, ref activeEndUtc);

        var nextDayCheckUtc = DateTime.MaxValue;
        bool nextDayUnknown = false;
        if (dayEndUtc is { } end && end > nowUtc)
        {
            if (end - nowUtc > NoticePeriod)
            {
                nextDayCheckUtc = end - NoticePeriod;
            }
            else
            {
                nextDayCheckUtc = end;
                if (nextDay is { IsPartial: false, LastCompleteReadAt: not null })
                    FindBoundaries(nextDay, nowUtc, ref nextStartUtc, ref activeEndUtc);
                else
                    nextDayUnknown = true;
            }
        }

        var status = TrayMeetingStatus.Free;
        var nextMeetingCheckUtc = DateTime.MaxValue;
        if (activeEndUtc != DateTime.MaxValue)
        {
            status = TrayMeetingStatus.Busy;
            nextMeetingCheckUtc = activeEndUtc;
        }
        else if (nextStartUtc != DateTime.MaxValue && nextStartUtc - nowUtc <= NoticePeriod)
        {
            status = TrayMeetingStatus.Upcoming;
            nextMeetingCheckUtc = nextStartUtc;
        }
        else if (nextDayUnknown)
        {
            status = TrayMeetingStatus.Unknown;
        }
        else if (nextStartUtc != DateTime.MaxValue)
        {
            nextMeetingCheckUtc = nextStartUtc - NoticePeriod;
        }

        return (status, nextMeetingCheckUtc < nextDayCheckUtc ? nextMeetingCheckUtc : nextDayCheckUtc,
            status == TrayMeetingStatus.Busy ? activeEndUtc : status == TrayMeetingStatus.Upcoming ? nextStartUtc : DateTime.MaxValue);
    }

    // Tooltip is computed from the same confirmed state as the icon. Countdown changes
    // are scheduled independently, so Windows does not get a replacement icon each minute.
    internal static (TrayMeetingStatus Status, DateTime NextCheckUtc, string Tooltip) Present(
        CalendarDay? day, DateTime nowUtc, TimeZoneInfo localZone, CalendarDay? nextDay = null, DateTime? dayEndUtc = null)
    {
        var (status, nextCheck, boundary) = EvaluateDetails(day, nowUtc, nextDay, dayEndUtc);
        string tooltip;
        switch (status)
        {
            case TrayMeetingStatus.Busy:
                var localEnd = TimeZoneInfo.ConvertTimeFromUtc(boundary, localZone);
                tooltip = "Идёт встреча · до " + localEnd.ToString("HH:mm", CultureInfo.InvariantCulture);
                break;
            case TrayMeetingStatus.Upcoming:
                int remaining = Math.Max(1, (int)Math.Ceiling((boundary - nowUtc).TotalMinutes));
                tooltip = "До встречи " + remaining.ToString(CultureInfo.InvariantCulture) + " мин";
                var nextMinute = boundary.AddMinutes(1 - remaining);
                if (nextMinute < nextCheck)
                    nextCheck = nextMinute;
                break;
            case TrayMeetingStatus.Free:
                tooltip = "Сейчас свободно";
                break;
            default:
                tooltip = "Данные календаря недоступны";
                break;
        }
        return (status, nextCheck, tooltip);
    }

    private static void FindBoundaries(CalendarDay day, DateTime nowUtc, ref DateTime nextStartUtc, ref DateTime activeEndUtc)
    {
        foreach (var appointment in day.Appointments)
        {
            if (appointment.IsAllDay)
                continue;

            var startUtc = AgendaLayout.StartUtc(appointment);
            var endUtc = AgendaLayout.EndUtc(appointment);
            if (endUtc <= startUtc || endUtc <= nowUtc)
                continue;

            if (startUtc <= nowUtc)
            {
                if (endUtc < activeEndUtc)
                    activeEndUtc = endUtc;
            }
            else if (startUtc < nextStartUtc)
            {
                nextStartUtc = startUtc;
            }
        }
    }
}
