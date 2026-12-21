using OutlookAgenda;

internal static class MeetingReminderChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var now = new DateTime(2026, 12, 10, 23, 50, 0, DateTimeKind.Utc);
        var maximumAge = TimeSpan.FromMinutes(1);
        var preferences = new AgendaPreferences().Reminders;
        CalendarAppointment Meeting(string id, int minutes, bool allDay = false) =>
            new(id, "store", id, "", now.AddMinutes(minutes), now.AddMinutes(minutes + 30), allDay, false);
        CalendarDay Day(params CalendarAppointment[] appointments) => new(appointments, now, now, false);
        IReadOnlyList<MeetingReminderNotice> Upcoming(params CalendarDay?[] days) =>
            MeetingReminderSchedule.Upcoming(days, now, maximumAge, preferences);

        var underway = Meeting("underway", 0);
        var earlier = Meeting("earlier", 3);
        var first = Meeting("first", 15);
        var second = Meeting("second", 15);
        var outOfWindow = Meeting("out of window", 16);
        var allDay = Meeting("all day", 8, allDay: true);
        var empty = Meeting("empty", 5) with { EndUtc = now.AddMinutes(5) };

        var today = Day(underway, earlier, allDay, empty);
        var tomorrow = Day(first, second, earlier, outOfWindow);
        var eligible = Upcoming(today, tomorrow);
        var schedule = new MeetingReminderSchedule();
        check("All due meeting reminders are delivered together in start order across midnight",
            schedule.TakeDue(eligible, now).SequenceEqual([new(earlier, MeetingReminderPhase.Second),
                new(first, MeetingReminderPhase.First), new(second, MeetingReminderPhase.First)]) &&
            schedule.TakeDue(eligible, now).Count == 0);

        var revised = first with { Subject = "New subject", Attendees = ["New attendee"] };
        check("A fresh copy of the same occurrence does not produce a repeat reminder",
            schedule.TakeDue(Upcoming(today, Day(revised, second)), now).Count == 0);
        check("Expired pending notifications are skipped, even if the meeting is still in progress",
            MeetingReminderSchedule.Upcoming([today, tomorrow], now.AddMinutes(15), TimeSpan.FromMinutes(16), preferences)
                .Select(notice => notice.Appointment).SequenceEqual([outOfWindow]));

        var old = tomorrow with { LastReadAt = now.AddMinutes(-2), LastCompleteReadAt = now.AddMinutes(-2) };
        var partial = today with { IsPartial = true };
        var futureRead = today with { LastCompleteReadAt = now.AddSeconds(1) };
        check("Incomplete, stale, future-dated, and unavailable reads cannot produce reminders",
            Upcoming(partial, old).Count == 0 && Upcoming(futureRead, null).Count == 0 &&
            Upcoming(null, null).Count == 0);

        var repeating = first with { IsRecurring = true, GlobalId = "series" };
        var nextInstance = repeating with { StartUtc = now.AddMinutes(10) };
        var newer = new MeetingReminderSchedule();
        var recurring = Upcoming(null, Day(repeating, nextInstance));
        check("Recurring meetings are scheduled per occurrence",
            newer.TakeDue(recurring, now).Select(notice => notice.Appointment).SequenceEqual([nextInstance, repeating]));

        var stages = new MeetingReminderSchedule();
        var firstStage = Upcoming(Day(first)).Single();
        var secondStage = RefreshAt(now.AddMinutes(10), first).Single();
        var finalStage = RefreshAt(now.AddMinutes(14), first).Single();
        check("One occurrence has 15, 5 and 1 minute phases, with a second and final phase after dismissal",
            firstStage.Phase == MeetingReminderPhase.First && secondStage.Phase == MeetingReminderPhase.Second &&
            finalStage.Phase == MeetingReminderPhase.Final && stages.TakeDue([firstStage], now).SequenceEqual([firstStage]) &&
            stages.TakeDue([secondStage], now.AddMinutes(10)).SequenceEqual([secondStage]) &&
            stages.TakeDue([finalStage], now.AddMinutes(14)).SequenceEqual([finalStage]));
        check("An already visible reminder plays each new phase only once",
            stages.TakeDue([finalStage, firstStage, secondStage], now.AddMinutes(14)).Count == 0);

        var overlapping = new MeetingReminderSchedule();
        var laterStage = new MeetingReminderNotice(Meeting("later", 25), MeetingReminderPhase.First);
        check("Advancing an existing reminder does not suppress another meeting at the same time",
            overlapping.TakeDue([firstStage], now).SequenceEqual([firstStage]) &&
            overlapping.TakeDue([secondStage, laterStage], now.AddMinutes(10)).SequenceEqual([secondStage, laterStage]) &&
            overlapping.TakeDue([secondStage, laterStage], now.AddMinutes(10)).Count == 0);

        var late = new MeetingReminderSchedule();
        check("A late launch sends only the current phase and suppresses earlier phases after clock rollback",
            late.TakeDue([finalStage], now.AddMinutes(14)).SequenceEqual([finalStage]) &&
            late.TakeDue([firstStage, secondStage, finalStage], now.AddMinutes(14)).Count == 0);
        var resumed = new MeetingReminderSchedule();
        check("A dismissed first phase can advance directly to the final phase when the previous read was incomplete",
            resumed.TakeDue([firstStage], now).SequenceEqual([firstStage]) &&
            resumed.TakeDue(Upcoming(partial, old), now.AddMinutes(10)).Count == 0 &&
            resumed.TakeDue([finalStage], now.AddMinutes(14)).SequenceEqual([finalStage]) &&
            resumed.TakeDue([secondStage], now.AddMinutes(14)).Count == 0);

        var custom = preferences with { FirstMinutes = 90, SecondMinutes = 20 };
        var far = Meeting("far", 88);
        var soon = Meeting("soon", 19);
        var earliestNextDate = Meeting("after daylight change", 1440);
        check("Editable first and second phases apply outside the tray notification window",
            MeetingReminderSchedule.Upcoming([null, null, Day(far, soon)], now, maximumAge, custom)
                .SequenceEqual([new MeetingReminderNotice(soon, MeetingReminderPhase.Second),
                    new MeetingReminderNotice(far, MeetingReminderPhase.First)]));
        check("A 24-hour lead can include a third local calendar date",
            MeetingReminderSchedule.Upcoming([null, null, Day(earliestNextDate)], now, maximumAge,
                custom with { FirstMinutes = 1440 }).Single() == new MeetingReminderNotice(earliestNextDate, MeetingReminderPhase.First));

        check("A canceled appointment cannot open a reminder at any threshold",
            Upcoming(Day(earlier with { IsCanceled = true })).Count == 0);

        var movedSchedule = new MeetingReminderSchedule();
        var movedFirst = first with { StartUtc = now.AddMinutes(12) };
        var movedNotice = Upcoming(Day(movedFirst)).Single();
        check("A new start time resets the reminder phases even after manual dismissal",
            movedSchedule.TakeDue([finalStage], now).Count == 1 &&
            movedSchedule.TakeDue([movedNotice], now).SequenceEqual([movedNotice]) &&
            movedSchedule.TakeDue([movedNotice], now).Count == 0);

        CheckCalendarReconciliation(check, maximumAge);

        IReadOnlyList<MeetingReminderNotice> RefreshAt(DateTime time, CalendarAppointment appointment) =>
            MeetingReminderSchedule.Upcoming([new CalendarDay([appointment], time, time, false)],
                time, maximumAge, preferences);
    }

    private static void CheckCalendarReconciliation(Action<string, bool> check, TimeSpan maximumAge)
    {
        var midnight = new DateTime(2026, 12, 11);
        var range = new CalendarRange(midnight, 2);
        var now = AgendaLayout.DayBoundsUtc(midnight).Start.AddMinutes(5);
        var startUtc = now.AddMinutes(-10);
        var meeting = new CalendarAppointment("overnight", "store", "Old subject", "https://vcs.example.org/old",
            startUtc.ToLocalTime(), startUtc.AddMinutes(30).ToLocalTime(), false, false);

        CalendarSnapshot Snapshot(CalendarAppointment[] appointments, int skipped = 0, DateTime? readAt = null) =>
            new(range, new CalendarReadResult(appointments, skipped), readAt ?? now);
        CalendarAppointment? Resolve(CalendarSnapshot snapshot, CalendarAppointment? previous = null) =>
            snapshot.ResolveReminder(previous ?? meeting, now, maximumAge);

        var previous = new CalendarSnapshot(new(midnight.AddDays(-1), 2), new([meeting], 0), now.AddSeconds(-10));
        check("A fresh complete read confirms removal even for an overnight meeting that started yesterday",
            Resolve(Snapshot([]).Merge(previous, midnight)) is null);
        check("A partial, stale or future-dated read cannot confirm absence or replace the reminder with stale details",
            Resolve(Snapshot([], skipped: 1).Merge(previous, midnight)) == meeting &&
            Resolve(Snapshot([], readAt: now - maximumAge - TimeSpan.FromSeconds(1))) == meeting &&
            Resolve(Snapshot([meeting with { Subject = "Future read" }], readAt: now.AddSeconds(1))) == meeting);

        var canceled = meeting with { IsCanceled = true };
        var partial = Snapshot([canceled], skipped: 1).Merge(previous, midnight);
        check("A cancellation from a partial read clears its reminder and any copy in the calendar cache",
            Resolve(partial) is null && partial.AppointmentsOn(midnight) is { Count: 0 } && canceled.GetMeetingLink() is null);

        var moved = meeting with
        {
            Location = string.Empty, ConferenceUrl = "https://new.example.org/join",
            Start = meeting.Start.AddDays(2), End = meeting.End.AddDays(2),
            StartUtc = meeting.StartUtc.AddDays(2), EndUtc = meeting.EndUtc.AddDays(2)
        };
        check("A move to another day is read from the latest Outlook response even when some items were skipped",
            Resolve(Snapshot([moved], skipped: 1).Merge(previous, midnight)) == moved &&
            Resolve(Snapshot([moved]).RestrictConferenceLinks([]))?.GetMeetingLink() is null);

        var ended = meeting with { End = midnight.AddMinutes(-1), EndUtc = now.AddMinutes(-6) };
        check("A complete read outside an ended meeting's dates preserves its open reminder",
            Resolve(Snapshot([]), ended) == ended);

        var dated = meeting with { IsRecurring = true,
            GlobalId = CalendarAppointment.GlobalObjectIdSignature + "07EA0C0A" + new string('0', 40) };
        var movedException = moved with { IsRecurring = true, GlobalId = dated.GlobalId };
        var differentOccurrence = movedException with
        {
            GlobalId = CalendarAppointment.GlobalObjectIdSignature + "07EA0C0C" + new string('0', 40)
        };
        check("A dated recurrence exception survives a move without matching another occurrence of the series",
            Resolve(Snapshot([differentOccurrence, movedException]), dated) == movedException &&
            Resolve(Snapshot([differentOccurrence]), dated) is null);
    }
}
