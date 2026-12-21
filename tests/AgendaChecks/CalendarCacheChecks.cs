namespace OutlookAgenda;

internal static class CalendarCacheChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var day = new DateTime(2026, 12, 8);
        var tomorrow = day.AddDays(1);
        var dayAfterTomorrow = day.AddDays(2);
        var todayRange = new CalendarRange(day, 1);
        var threeDayRange = new CalendarRange(day, 3);
        var originalToday = Meeting(day, "original");
        var updatedToday = Meeting(day, "updated");
        var retainedTomorrow = Meeting(tomorrow, "tomorrow");
        var wide = new CalendarSnapshot(threeDayRange, new CalendarReadResult([originalToday, retainedTomorrow], 0), day);
        var narrow = new CalendarSnapshot(todayRange, new CalendarReadResult([updatedToday], 0), day.AddMinutes(1));
        var merged = narrow.Merge(wide, day);

        check(merged.AppointmentsOn(day)?.Single() == updatedToday, "A shorter read replaces covered dates");
        check(merged.AppointmentsOn(tomorrow)?.Single() == retainedTomorrow, "A late narrow result keeps previously read days");
        check(merged.AppointmentsOn(dayAfterTomorrow)?.Count == 0 && merged.AppointmentsOn(day.AddDays(3)) is null,
            "Retained empty dates remain distinct from unread dates");
        check(wide.AppointmentsOn(day)?.Single() == originalToday &&
            merged.OldestCompleteReadIn(todayRange) == day.AddMinutes(1) &&
            merged.OldestCompleteReadIn(threeDayRange) == day,
            "Merging preserves the original and tracks complete reads in each visible range");

        var partialTime = day.AddMinutes(2);
        var partialNarrow = new CalendarSnapshot(todayRange, new CalendarReadResult([], 1), partialTime).Merge(merged, day);
        check(partialNarrow.DayOn(day) is { IsPartial: true } partial && partial.Appointments.Single() == updatedToday &&
            partial.LastReadAt == partialTime && partial.LastCompleteReadAt == day.AddMinutes(1) &&
            partialNarrow.DayOn(tomorrow) is { IsPartial: false, Appointments.Count: 1 },
            "A partial read retains the last complete day with its original timestamp and only marks affected dates");
        check(partialNarrow.HasPartialDaysIn(threeDayRange) &&
            !partialNarrow.HasPartialDaysIn(new CalendarRange(tomorrow, 2)) &&
            partialNarrow.OldestCompleteReadIn(todayRange) == day.AddMinutes(1) &&
            partialNarrow.OldestCompleteReadIn(threeDayRange) == day,
            "A partial read keeps the last complete timestamp and warnings scoped to the visible dates");

        var secondPartial = new CalendarSnapshot(todayRange, new CalendarReadResult([originalToday], 1), day.AddMinutes(3));
        var repeatedPartial = secondPartial.Merge(partialNarrow, day);
        check(repeatedPartial.DayOn(day) is { IsPartial: true } repeated && repeated.Appointments.Single() == updatedToday &&
            repeated.LastReadAt == day.AddMinutes(3) && repeated.LastCompleteReadAt == day.AddMinutes(1),
            "A second partial read still uses the last complete schedule");
        var completeEmpty = new CalendarSnapshot(todayRange, new CalendarReadResult([], 0), day.AddMinutes(4))
            .Merge(repeatedPartial, day);
        check(completeEmpty.DayOn(day) is { IsPartial: false, Appointments.Count: 0 } &&
            completeEmpty.OldestCompleteReadIn(todayRange) == day.AddMinutes(4),
            "A complete empty response removes deleted meetings and clears the partial status");

        var partialWide = new CalendarSnapshot(threeDayRange, new CalendarReadResult([retainedTomorrow], 1), day);
        var partialOnly = secondPartial.Merge(partialWide, day);
        check(partialOnly.OldestCompleteReadIn(threeDayRange) is null &&
            partialOnly.AppointmentsOn(day)?.Single() == originalToday &&
            partialOnly.AppointmentsOn(tomorrow)?.Single() == retainedTomorrow,
            "Without full data, a day shows the latest partial response and retains previously covered days");
        check(partialOnly.OldestCompleteReadIn(new CalendarRange(day.AddDays(7), 1)) is null,
            "An unread visible range has no complete timestamp");
        var completeNarrow = narrow.Merge(partialWide, day);
        check(!completeNarrow.HasPartialDaysIn(todayRange) && completeNarrow.HasPartialDaysIn(threeDayRange),
            "A complete narrow read clears the warning only for dates it actually refreshed");
        check(completeNarrow.OldestCompleteReadIn(threeDayRange) is null &&
            completeNarrow.OldestCompleteReadIn(todayRange) == day.AddMinutes(1),
            "The tray timestamp requires a complete snapshot for every visible date");

        var meetingAcrossDates = new CalendarAppointment("one-off", "store", "Previously public", "https://example.com/meet",
            day.AddHours(19), tomorrow.AddHours(8), false, false)
        {
            CategoryColor = 0xff141517,
            ConferenceUrl = "https://tc.meetings.example/c/12345",
            Attendees = ["Previously visible attendee"]
        };
        var seriesToday = Meeting(day, "Previously public occurrence") with
        {
            EntryId = "series",
            IsRecurring = true,
            GlobalId = "global-series"
        };
        var seriesTomorrow = Meeting(tomorrow, "Other occurrence") with
        {
            EntryId = "series",
            IsRecurring = true,
            GlobalId = "global-series",
            ConferenceUrl = "https://retained.meetings.example/c/54321"
        };
        var cachedPublic = new CalendarSnapshot(threeDayRange,
            new CalendarReadResult([meetingAcrossDates, seriesToday, seriesTomorrow], 0), day);
        var afterDomainChange = cachedPublic.RestrictConferenceLinks(["retained.meetings.example"]);
        var clearedMeeting = meetingAcrossDates with { ConferenceUrl = "" };
        check(afterDomainChange.AppointmentsOn(day)?.Single(item => item.EntryId == "one-off") == clearedMeeting &&
            afterDomainChange.AppointmentsOn(tomorrow)?.Single(item => item.EntryId == "one-off") == clearedMeeting &&
            afterDomainChange.AppointmentsOn(tomorrow)?.Single(item => item.IsRecurring) == seriesTomorrow &&
            afterDomainChange.OldestCompleteReadIn(threeDayRange) == day &&
            cachedPublic.AppointmentsOn(day)?.Single(item => item.EntryId == "one-off") == meetingAcrossDates,
            "Removing a conference domain clears only its extracted links and preserves explicit locations across retained days");
        var privateRead = new CalendarSnapshot(todayRange, new CalendarReadResult([
            meetingAcrossDates with { EntryId = "ONE-OFF", IsPrivate = true },
            seriesToday with { EntryId = "exception", IsPrivate = true }
        ], 1), partialTime).Merge(cachedPublic, day);
        check(privateRead.AppointmentsOn(day)?.Single(item => item.EntryId == "one-off") is
            { IsPrivate: true, Subject: "Частная встреча", Location: "", CategoryColor: null, ConferenceUrl: "", Attendees.Count: 0 } &&
            privateRead.AppointmentsOn(tomorrow)?.Single(item => item.EntryId == "one-off") is
            { IsPrivate: true, Subject: "Частная встреча", Location: "", CategoryColor: null, ConferenceUrl: "", Attendees.Count: 0 },
            "A newly private meeting has its metadata hidden in every retained day");
        var maskedMeeting = privateRead.AppointmentsOn(day)!.Single(item => item.EntryId == "one-off");
        check((maskedMeeting with { IsPrivate = false }).Attendees.Count == 0,
            "Attendees removed by the privacy mask are cleared from the retained data");
        check(privateRead.AppointmentsOn(day)?.Single(item => item.IsRecurring) is { IsPrivate: true } &&
            privateRead.AppointmentsOn(tomorrow)?.Single(item => item.IsRecurring) == seriesTomorrow &&
            cachedPublic.AppointmentsOn(day)?.Single(item => item.IsRecurring) == seriesToday,
            "A private exception masks only its cached occurrence without changing sibling or original snapshots");
        check(secondPartial.Merge(privateRead, day).AppointmentsOn(day)?.Single(item => item.IsRecurring) is { IsPrivate: true },
            "Repeated partial reads never restore details known to be private");

        const string globalIdPrefix = "040000008200E00074C5B7101A82E008";
        const string globalIdTail = "0102030405060708000000000000000004000000AABBCCDD";
        var cachedException = seriesToday with
        {
            GlobalId = globalIdPrefix + "07EA0C08" + globalIdTail,
            Location = "https://example.com/meet",
            CategoryColor = 0xff141517
        };
        var movedException = cachedException with
        {
            Start = cachedException.Start.AddHours(2),
            End = cachedException.End.AddHours(2),
            StartUtc = cachedException.StartUtc.AddHours(2),
            EndUtc = cachedException.EndUtc.AddHours(2),
            IsPrivate = true,
            Subject = "Частная встреча",
            Location = "",
            CategoryColor = null
        };
        var datedSibling = seriesTomorrow with { GlobalId = globalIdPrefix + "07EA0C09" + globalIdTail };
        var oldExceptions = new CalendarSnapshot(threeDayRange, new CalendarReadResult([cachedException, datedSibling], 0), day);
        var movedPartial = new CalendarSnapshot(todayRange, new CalendarReadResult([movedException], 1), partialTime);
        var maskedMoved = movedPartial.Merge(oldExceptions, day);
        check(maskedMoved.AppointmentsOn(day)?.Single() is { IsPrivate: true, Subject: "Частная встреча", Location: "", CategoryColor: null } &&
            maskedMoved.AppointmentsOn(tomorrow)?.Single() == datedSibling &&
            oldExceptions.AppointmentsOn(day)?.Single() == cachedException,
            "A moved private exception masks its stale details using the original dated ID without masking a sibling");

        var cleanGlobalId = globalIdPrefix + "00000000" + globalIdTail;
        var cleanCached = cachedException with { GlobalId = cleanGlobalId };
        var cleanPrevious = new CalendarSnapshot(todayRange, new CalendarReadResult([cleanCached], 0), day);
        var cleanPrivate = new CalendarSnapshot(todayRange, new CalendarReadResult([movedException with { GlobalId = cleanGlobalId }], 1), partialTime);
        check(cleanPrivate.Merge(cleanPrevious, day).AppointmentsOn(day)?.Single() == cleanCached,
            "An undated series ID by itself does not identify a moved private exception");

        var invalidDateId = globalIdPrefix + "07EA021E" + globalIdTail;
        var invalidCached = cachedException with { GlobalId = invalidDateId };
        var invalidPrevious = new CalendarSnapshot(todayRange, new CalendarReadResult([invalidCached], 0), day);
        var invalidPrivate = new CalendarSnapshot(todayRange,
            new CalendarReadResult([movedException with { GlobalId = invalidDateId }], 1), partialTime);
        check(invalidPrivate.Merge(invalidPrevious, day).AppointmentsOn(day)?.Single() == invalidCached,
            "An invalid occurrence date does not identify a moved private exception");

        var rolloverRange = new CalendarRange(tomorrow, 3);
        check(threeDayRange.Intersects(rolloverRange) && !todayRange.Intersects(rolloverRange),
            "Results returning after midnight must overlap current dates");
        var rollover = wide.Merge(previous: null, tomorrow);
        check(!rollover.HasDataIn(todayRange) && rollover.AppointmentsOn(tomorrow)?.Single() == retainedTomorrow,
            "An overlapping response after midnight omits yesterday");
        check(rollover.AppointmentsOn(tomorrow.AddDays(2)) is null,
            "A newly visible date after midnight remains unread until it is fetched");

        var throughNineDays = new CalendarRange(day, CalendarRange.MaximumDays);
        var throughNineDaysAfterMidnight = new CalendarRange(tomorrow, CalendarRange.MaximumDays);
        var beforeMidnight = new CalendarSnapshot(throughNineDays, new CalendarReadResult([], 0), day);
        var afterMidnight = new CalendarSnapshot(throughNineDaysAfterMidnight, new CalendarReadResult([], 0), tomorrow);
        var pruned = beforeMidnight.RetainFrom(tomorrow);
        check(pruned.AppointmentsOn(day) is null && pruned.AppointmentsOn(dayAfterTomorrow)?.Count == 0 &&
            pruned.OldestCompleteReadIn(new CalendarRange(tomorrow, CalendarRange.MaximumDays - 1)) == day &&
            pruned.OldestCompleteReadIn(throughNineDaysAfterMidnight) is null,
            "Rolling the day retains future coverage without advancing the read timestamp");
        var advanced = afterMidnight.Merge(pruned, tomorrow);
        check(advanced.DayOn(tomorrow.AddDays(CalendarRange.MaximumDays - 1)) is not null &&
            advanced.DayOn(tomorrow.AddDays(CalendarRange.MaximumDays)) is null &&
            advanced.DayOn(day) is null, "Merged coverage stays within the nine-day window");
    }

    private static CalendarAppointment Meeting(DateTime date, string name) =>
        new(name, "store", name, "", date.AddHours(12), date.AddHours(13), false, false);
}
