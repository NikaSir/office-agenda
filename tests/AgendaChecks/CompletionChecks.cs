namespace OutlookAgenda;

internal static class CompletionChecks
{
    public static void Run(Action<string, bool> check, Func<CalendarAppointment, DateTime, bool> completed)
    {
        var day = new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
        CalendarAppointment Item(string name, DateTime start, DateTime end, bool allDay = false) =>
            new(name, "store", name, "", start, end, allDay, false);

        var meeting = Item("meeting", day.AddHours(11), day.AddHours(12.5)) with
        {
            CategoryColor = 0x008B26
        };
        check("Future meeting keeps its category appearance", !completed(meeting, day.AddHours(10)));
        check("In-progress meeting keeps its active appearance", !completed(meeting, day.AddHours(12)));
        check("Meeting stays colored until the exact UTC end", !completed(meeting, meeting.EndUtc.AddTicks(-1)));
        check("Meeting turns gray at the exact UTC end", completed(meeting, meeting.EndUtc));
        check("Finished meeting remains gray", completed(meeting, meeting.EndUtc.AddHours(2)));
        check("Completed private meeting is also gray", completed(meeting with { IsPrivate = true }, meeting.EndUtc));

        var instant = Item("instant", day.AddHours(14), day.AddHours(14));
        check("Point appointment turns gray at its scheduled time",
            !completed(instant, instant.EndUtc.AddTicks(-1)) && completed(instant, instant.EndUtc));

        var crossesMidnight = Item("overnight", day.AddHours(23), day.AddHours(26));
        check("Previous day's start does not make an overnight meeting gray",
            !completed(crossesMidnight, day.AddHours(25)) && completed(crossesMidnight, day.AddHours(26)));

        var crossesWorkEnd = Item("late meeting", day.AddHours(17), day.AddHours(19));
        var workView = AgendaTimelineLayout.Build([crossesWorkEnd], day, TimeZoneInfo.Utc, AgendaWorkHours.Default);
        check("Work-hours clipping does not advance the start of gray styling",
            workView.Blocks.Count == 1
            && !completed(workView.Blocks[0].Appointment, day.AddHours(18))
            && completed(workView.Blocks[0].Appointment, day.AddHours(19)));

        var firstHour = new DateTimeOffset(2026, 10, 25, 2, 45, 0, TimeSpan.FromHours(2));
        var secondHour = new DateTimeOffset(2026, 10, 25, 2, 15, 0, TimeSpan.FromHours(1));
        var clockRollback = Item("repeated hour", firstHour.DateTime, secondHour.DateTime) with
        {
            StartUtc = firstHour.UtcDateTime,
            EndUtc = secondHour.UtcDateTime
        };
        check("Repeated-hour meeting completion follows Outlook UTC times",
            !completed(clockRollback, firstHour.UtcDateTime.AddMinutes(15))
            && completed(clockRollback, secondHour.UtcDateTime));

        var allDayEvent = Item("all day", day, day.AddDays(1), true);
        check("An all-day event remains colored through its final day",
            !completed(allDayEvent, day.AddHours(23)));
        check("An all-day event turns gray at the start of the next day",
            completed(allDayEvent, allDayEvent.EndUtc));
    }
}
