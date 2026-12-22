namespace OutlookAgenda;

internal static class TrayMeetingStatusChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        var meeting = Appointment("first", now.AddMinutes(20), now.AddMinutes(40));
        var laterMeeting = Appointment("later", now.AddMinutes(30), now.AddMinutes(50));
        var day = Day([meeting, laterMeeting]);
        var noticeTime = meeting.StartUtc.AddMinutes(-15);
        var maximumAge = TimeSpan.FromSeconds(60);
        check("Slow refresh preserves last complete fresh data and tray colour",
            TrayMeetingAvailability.Evaluate(TrayMeetingAvailability.FreshDay(day, now.AddSeconds(12), maximumAge, true, false), now.AddSeconds(12)).Status == TrayMeetingStatus.Free);
        check("Actual failure, partial or expired data still clears tray colour",
            TrayMeetingAvailability.FreshDay(day, now, maximumAge, false, true) is null &&
            TrayMeetingAvailability.FreshDay(day with { IsPartial = true }, now, maximumAge, true, false) is null &&
            TrayMeetingAvailability.FreshDay(day, now.AddSeconds(61), maximumAge, true, false) is null);

        check("The tray stays neutral without a reliable calendar day",
            TrayMeetingAvailability.Evaluate(null, now) == (TrayMeetingStatus.Unknown, DateTime.MaxValue) &&
            TrayMeetingAvailability.Evaluate(day with { LastCompleteReadAt = null }, now) ==
                (TrayMeetingStatus.Unknown, DateTime.MaxValue));
        check("The tray stays neutral during a partial calendar read, including a cached active meeting",
            TrayMeetingAvailability.Evaluate(day with { IsPartial = true }, meeting.StartUtc) ==
                (TrayMeetingStatus.Unknown, DateTime.MaxValue));
        check("A complete empty calendar day is free",
            TrayMeetingAvailability.Evaluate(Day([]), now) == (TrayMeetingStatus.Free, DateTime.MaxValue));
        check("The tray stays free until 15 minutes before the next meeting",
            TrayMeetingAvailability.Evaluate(day, noticeTime.AddTicks(-1)) == (TrayMeetingStatus.Free, noticeTime));
        check("The tray warns from the exact 15-minute boundary until the meeting starts",
            TrayMeetingAvailability.Evaluate(day, noticeTime) == (TrayMeetingStatus.Upcoming, meeting.StartUtc) &&
            TrayMeetingAvailability.Evaluate(day, meeting.StartUtc.AddTicks(-1)) ==
                (TrayMeetingStatus.Upcoming, meeting.StartUtc));
        check("An active meeting takes precedence over a later meeting within 15 minutes",
            TrayMeetingAvailability.Evaluate(day, meeting.StartUtc) == (TrayMeetingStatus.Busy, meeting.EndUtc));
        check("Overlapping meetings keep the tray busy after the first meeting ends",
            TrayMeetingAvailability.Evaluate(day, laterMeeting.StartUtc) == (TrayMeetingStatus.Busy, meeting.EndUtc) &&
            TrayMeetingAvailability.Evaluate(day, meeting.EndUtc) == (TrayMeetingStatus.Busy, laterMeeting.EndUtc));
        check("The tray becomes free at the last meeting's exact end",
            TrayMeetingAvailability.Evaluate(day, laterMeeting.EndUtc) == (TrayMeetingStatus.Free, DateTime.MaxValue));

        var overnight = Appointment("overnight", now.Date.AddMinutes(-30), now.Date.AddMinutes(15));
        check("A meeting spanning midnight remains busy on the next calendar day",
            TrayMeetingAvailability.Evaluate(Day([overnight]), now.Date) == (TrayMeetingStatus.Busy, overnight.EndUtc));

        var allDay = Appointment("all-day", now.Date, now.Date.AddDays(1), isAllDay: true);
        var point = Appointment("point", now, now);
        var invalid = Appointment("invalid", now.AddMinutes(1), now);
        check("All-day entries and meetings without a positive duration leave the tray free",
            TrayMeetingAvailability.Evaluate(Day([allDay, point, invalid]), now) ==
                (TrayMeetingStatus.Free, DateTime.MaxValue));

        var midnight = now.Date.AddDays(1);
        var midnightNotice = midnight.AddMinutes(-15);
        var midnightMeeting = Appointment("midnight", midnight, midnight.AddMinutes(30));
        var emptyToday = Day([]);
        var tomorrow = Day([midnightMeeting]);
        check("Tomorrow does not affect the tray until the 15-minute lookahead reaches midnight",
            TrayMeetingAvailability.Evaluate(emptyToday, midnightNotice.AddTicks(-1), tomorrow, midnight) ==
                (TrayMeetingStatus.Free, midnightNotice));
        check("A midnight meeting appears in the tray at its exact previous-day warning boundary",
            TrayMeetingAvailability.Evaluate(emptyToday, midnightNotice, tomorrow, midnight) ==
                (TrayMeetingStatus.Upcoming, midnight));
        check("A complete empty tomorrow keeps the tray free until midnight",
            TrayMeetingAvailability.Evaluate(emptyToday, midnightNotice, Day([]), midnight) ==
                (TrayMeetingStatus.Free, midnight));
        check("The tray stops reporting free once its lookahead enters an unread or partial tomorrow",
            TrayMeetingAvailability.Evaluate(emptyToday, midnightNotice, dayEndUtc: midnight) ==
                (TrayMeetingStatus.Unknown, midnight) &&
            TrayMeetingAvailability.Evaluate(emptyToday, midnightNotice, tomorrow with { IsPartial = true }, midnight) ==
                (TrayMeetingStatus.Unknown, midnight));

        var lateToday = Appointment("late", midnight.AddMinutes(-5), midnight.AddMinutes(15));
        check("An unread tomorrow does not hide a known upcoming or active meeting today",
            TrayMeetingAvailability.Evaluate(Day([lateToday]), midnightNotice, dayEndUtc: midnight) ==
                (TrayMeetingStatus.Upcoming, lateToday.StartUtc) &&
            TrayMeetingAvailability.Evaluate(Day([lateToday]), lateToday.StartUtc, dayEndUtc: midnight) ==
                (TrayMeetingStatus.Busy, midnight));

        CalendarDay Day(IReadOnlyList<CalendarAppointment> appointments) => new(appointments, now, now, IsPartial: false);
    }

    private static CalendarAppointment Appointment(string id, DateTime start, DateTime end, bool isAllDay = false) =>
        new(id, "store", "Meeting", "", start, end, isAllDay, false);
}
