namespace OutlookAgenda;

internal static class MeetingTransitionChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var minute = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        var meeting = new CalendarAppointment("one", "store", "Meeting", "",
            minute.AddSeconds(12), minute.AddSeconds(42), false, false);

        check("The next repaint is scheduled at a meeting start inside a minute",
            AgendaLayout.NextTransitionUtc(meeting, minute) == minute.AddSeconds(12));
        check("An active meeting schedules a repaint at its exact end",
            AgendaLayout.NextTransitionUtc(meeting, meeting.StartUtc) == minute.AddSeconds(42) &&
            AgendaLayout.NextTransitionUtc(meeting, minute.AddSeconds(41)) == meeting.EndUtc);
        check("A completed meeting needs no further transition",
            AgendaLayout.NextTransitionUtc(meeting, meeting.EndUtc) == DateTime.MaxValue);
        check("All-day entries schedule their end only",
            AgendaLayout.NextTransitionUtc(meeting with { IsAllDay = true }, minute) == meeting.EndUtc);
        var point = meeting with { EndUtc = meeting.StartUtc };
        check("Point appointments schedule one transition",
            AgendaLayout.NextTransitionUtc(point, minute) == point.StartUtc &&
            AgendaLayout.NextTransitionUtc(point, point.StartUtc) == DateTime.MaxValue);
    }
}
