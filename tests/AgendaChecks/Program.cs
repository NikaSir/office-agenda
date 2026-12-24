using OutlookAgenda;

int passed = 0;
void Check(string name, bool value)
{
    if (!value) throw new Exception($"Failed check: {name}");
    passed++;
    Console.WriteLine($"PASS {name}");
}

var day = new DateTime(2026, 12, 8);
CalendarAppointment Item(string label, DateTime start, DateTime end, bool allDay = false) =>
    new(label, "store", label, "", start, end, allDay, false);
Check("Column thresholds below and at 532 and 804 DIP",
    new[] { 1, 1, 2, 2, 3 }.SequenceEqual(new[] { 310d, 531.9, 532, 803.9, 804 }.Select(AgendaLayout.ColumnsForWidth)));
var zero = Item("zero", day, day);
var ending = Item("ending", day.AddHours(-2), day);
var overlaps = Item("overlaps", day.AddHours(-1), day.AddHours(1));
var allDay = Item("allDay", day, day.AddDays(1), true);
var tomorrow = Item("tomorrow", day.AddDays(1), day.AddDays(1).AddHours(1));
var ordinary = Item("ordinary", day.AddHours(12), day.AddHours(13));
Check("Day overlap, exact-day boundaries and all-day-first order",
    AgendaLayout.ForDay(new[] { ordinary, tomorrow, ending, zero, allDay, overlaps }, day)
        .SequenceEqual(new[] { allDay, overlaps, zero, ordinary }));
Check("Clip a meeting crossing midnight to the selected day",
    AgendaLayout.DisplayInterval(overlaps, day) == (day, day.AddHours(1)));
Check("Time marker placed after a meeting starting at the current time",
    AgendaLayout.CurrentTimeIndex(new[] { overlaps, ordinary }, ordinary.Start) == 2);
Check("Time marker placed before a meeting starting later",
    AgendaLayout.CurrentTimeIndex(new[] { overlaps, ordinary }, day) == 1);

var range = new CalendarRange(day, 9);
var snapshot = new CalendarSnapshot(range, new CalendarReadResult(new[] { ordinary }, 0), day.AddHours(8));
Check("Snapshot includes meetings on the first covered day", snapshot.AppointmentsOn(day)?.Single() == ordinary);
Check("Empty covered day distinguished from an unread day", snapshot.AppointmentsOn(day.AddDays(8))?.Count == 0 && snapshot.AppointmentsOn(day.AddDays(9)) is null);
Check("Unknown prior dates are outside the snapshot", snapshot.AppointmentsOn(day.AddDays(-1)) is null);
var partial = new CalendarSnapshot(new CalendarRange(day, 1), new CalendarReadResult(new[] { ordinary }, 2), day.AddHours(9));
Check("Partial snapshot retains its known meetings", partial.DayOn(day) is { IsPartial: true, Appointments.Count: 1 });
Check("Single-day refresh has exactly one covered day", partial.AppointmentsOn(day.AddDays(1)) is null);

var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
var fallBackDay = new DateTime(2026, 10, 25);
var actualStart = new DateTimeOffset(2026, 10, 25, 2, 45, 0, TimeSpan.FromHours(2));
var actualEnd = new DateTimeOffset(2026, 10, 25, 2, 15, 0, TimeSpan.FromHours(1));
var dst = Item("fallback", actualStart.DateTime, actualEnd.DateTime) with { StartUtc = actualStart.UtcDateTime, EndUtc = actualEnd.UtcDateTime };
Check("Former DST regression: retain a 30-minute appointment spanning rollback",
    AgendaLayout.ForDay(new[] { dst }, fallBackDay, timeZone).Count == 1);
Check("DST fallback preserves the two distinct local timestamps",
    AgendaLayout.DisplayInterval(dst, fallBackDay, timeZone) == (actualStart.DateTime, actualEnd.DateTime));
var (fallStart, fallEnd) = AgendaLayout.DayBoundsUtc(fallBackDay, timeZone);
Check("Day spanning the fall-back contains 25 actual hours", fallEnd - fallStart == TimeSpan.FromHours(25));
var (springStart, springEnd) = AgendaLayout.DayBoundsUtc(new DateTime(2026, 3, 29), timeZone);
Check("Day spanning the spring-forward contains 23 actual hours", springEnd - springStart == TimeSpan.FromHours(23));

var utc = TimeZoneInfo.Utc;
var utcDay = DateTime.SpecifyKind(day, DateTimeKind.Utc);
CalendarAppointment Timed(string label, double startMinute, double endMinute) =>
    Item(label, utcDay.AddMinutes(startMinute), utcDay.AddMinutes(endMinute));
var beforeBreak = Timed("before break", 480, 510);
var afterBreak = Timed("after break", 545, 630);
var spaced = AgendaTimelineLayout.Build([afterBreak, beforeBreak, allDay], utcDay, utc);
Check("Timeline uses exact minute positions and retains the free interval",
    spaced.Blocks.Count == 2 &&
    spaced.Blocks[0] is { StartMinute: 480, EndMinute: 510 } &&
    spaced.Blocks[1] is { StartMinute: 545, EndMinute: 630 });
Check("Timeline shows a full day with hourly labels and half-hour ticks",
    spaced.DurationMinutes == 1440 &&
    spaced.Ticks.Any(tick => tick is { Minute: 480, Label: "08:00" }) &&
    spaced.Ticks.Any(tick => tick is { Minute: 510, Label: null }) &&
    spaced.Ticks.Any(tick => tick is { Minute: 1380, Label: "23:00" }));
Check("Time marker aligns to minutes even inside a free interval",
    spaced.MinuteAt(utcDay.AddHours(8).AddMinutes(47)) == 527);

var longMeeting = Timed("long", 480, 600);
var sameStart = Timed("same start", 480, 510);
var middle = Timed("middle", 510, 555);
var withinMiddle = Timed("within middle", 520, 530);
var afterGroup = Timed("after group", 600, 660);
var input = new[] { longMeeting, sameStart, middle, withinMiddle, afterGroup };
var dense = AgendaTimelineLayout.Build(input, utcDay, utc);
var byId = dense.Blocks.ToDictionary(block => block.Appointment.EntryId);
Check("Overlapping meetings with an identical start stay in different columns",
    byId["long"].Column != byId["same start"].Column);
Check("Back-to-back meetings reuse a column while another meeting continues",
    byId["same start"].Column == byId["middle"].Column &&
    byId["middle"].Column != byId["within middle"].Column &&
    byId["long"].Column != byId["within middle"].Column);
Check("Overlapping groups are sized independently and layout is deterministic",
    dense.Blocks.Where(block => block.Appointment != afterGroup).All(block => block.ColumnCount == 3) &&
    byId["after group"] is { Column: 0, ColumnCount: 1 } &&
    dense.Blocks.SequenceEqual(AgendaTimelineLayout.Build(input.Reverse().ToArray(), utcDay, utc).Blocks));
var preparedDay = AgendaLayout.ForDay(input, utcDay, utc);
Check("Timeline uses the prepared calendar day without changing block order or columns",
    dense.Blocks.SequenceEqual(AgendaTimelineLayout.BuildForDay(preparedDay, utcDay, utc).Blocks));
Check("Compact day leaves room for both the all-day list and the timed scale",
    AgendaTimelineLayout.AllDaySectionLimit(50) is >= 26 and <= 30 &&
    AgendaTimelineLayout.AllDaySectionLimit(28) is > 0 and < 17 &&
    AgendaTimelineLayout.AllDaySectionLimit(500) == 81);

var edges = AgendaTimelineLayout.Build([
    Timed("crosses start", -45, 70), Timed("crosses end", 1380, 1500),
    Timed("ends at start", -60, 0), Timed("starts at end", 1440, 1500),
    Timed("point inside", 499, 499), Timed("point next day", 1440, 1440)
], utcDay, utc);
var clipped = edges.Blocks.ToDictionary(block => block.Appointment.EntryId);
Check("Timeline clips meetings precisely at midnight and excludes neighboring days",
    clipped.Count == 3 &&
    clipped["crosses start"] is { StartMinute: 0, EndMinute: 70 } &&
    clipped["crosses end"] is { StartMinute: 1380, EndMinute: 1440 });
Check("Zero-duration meeting keeps its minute on the timeline",
    clipped["point inside"] is { StartMinute: 499, EndMinute: 499 });

var fallTimeline = AgendaTimelineLayout.Build([dst], fallBackDay, timeZone);
Check("Repeated hour retains the 30-minute Outlook appointment and marker alignment",
    fallTimeline.DurationMinutes == 1500 &&
    fallTimeline.Blocks.Single() is { StartMinute: 165, EndMinute: 195 } &&
    fallTimeline.MinuteAt(actualStart.UtcDateTime.AddMinutes(15)) == 180);
Check("Both occurrences of the repeated hour appear on the scale",
    fallTimeline.Ticks.Where(tick => tick.Label?.StartsWith("02:00") == true)
        .Select(tick => tick.Minute).SequenceEqual(new[] { 120d, 180d }));
var springTimeline = AgendaTimelineLayout.Build([], new DateTime(2026, 3, 29), timeZone);
Check("Skipped spring-forward hour has no phantom tick or elapsed time",
    springTimeline.DurationMinutes == 1380 &&
    springTimeline.Ticks.Any(tick => tick is { Minute: 120, Label: "03:00" }) &&
    !springTimeline.Ticks.Any(tick => tick.Label?.StartsWith("02:") == true));

var standardHours = AgendaWorkHours.Default;
Check("Default work hours are 09:00 through 18:00",
    standardHours is { IsValid: true } &&
    standardHours.Start == new TimeOnly(9, 0) && standardHours.End == new TimeOnly(18, 0));
var workInput = new[]
{
    Timed("outside before", 405, 430), Timed("ends at opening", 480, 540),
    Timed("point at opening", 540, 540), Timed("overlaps opening", 500, 565),
    Timed("inside", 605, 645), Timed("overlaps closing", 1050, 1150),
    Timed("point at closing", 1080, 1080), Timed("starts at closing", 1080, 1095),
    Timed("outside after", 1140, 1200), allDay
};
var workTimeline = AgendaTimelineLayout.Build(workInput, utcDay, utc, standardHours);
var workBlocks = workTimeline.Blocks.ToDictionary(block => block.Appointment.EntryId);
Check("Work timeline spans just the local work window",
    workTimeline.StartUtc == utcDay.AddHours(9) && workTimeline.EndUtc == utcDay.AddHours(18) &&
    workTimeline.DurationMinutes == 540 && workTimeline.MinuteAt(utcDay.AddHours(12)) == 180 &&
    workTimeline.NonWorkingBands.Count == 0);
Check("Meetings outside are excluded and crossing meetings are clipped to the work window",
    workBlocks.Count == 4 && workTimeline.HiddenAppointments == 5 &&
    workBlocks["overlaps opening"] is { StartMinute: 0, EndMinute: 25 } &&
    workBlocks["overlaps closing"] is { StartMinute: 510, EndMinute: 540 } &&
    workBlocks["inside"] is { StartMinute: 65, EndMinute: 105 });
Check("Work window is closed at opening and open at closing for point events",
    workBlocks["point at opening"] is { StartMinute: 0, EndMinute: 0 } &&
    !workBlocks.ContainsKey("point at closing") &&
    !workBlocks.ContainsKey("ends at opening") && !workBlocks.ContainsKey("starts at closing"));
Check("Appointments clipped against the same opening minute still get distinct columns",
    workBlocks["overlaps opening"].Column != workBlocks["point at opening"].Column &&
    workBlocks["overlaps opening"].ColumnCount == 2 &&
    workBlocks["point at opening"].ColumnCount == 2);
Check("Work timeline clipping preserves original appointment details for open-in-Outlook",
    workBlocks["overlaps opening"].Appointment == workInput[3] &&
    workBlocks["overlaps closing"].Appointment == workInput[5]);
Check("Full timeline still shows out-of-hours appointments",
    AgendaTimelineLayout.Build(workInput, utcDay, utc) is
        { Blocks.Count: 9, HiddenAppointments: 0, NonWorkingBands.Count: 0 });
var fullWorkTimeline = AgendaTimelineLayout.Build(workInput, utcDay, utc, standardHours, showFullDay: true);
Check("Full timeline shades the time outside work hours without clipping any appointments",
    fullWorkTimeline is
    {
        DurationMinutes: 1440, Blocks.Count: 9, HiddenAppointments: 0,
        NonWorkingBands: [{ StartMinute: 0, EndMinute: 540 }, { StartMinute: 1080, EndMinute: 1440 }]
    });
var weekday = AgendaTimelineLayout.Build([], utcDay, utc, standardHours);
var saturday = AgendaTimelineLayout.Build([], utcDay.AddDays(4), utc, standardHours);
Check("Weekend uses the same work hours on the displayed date",
    saturday.StartUtc.DayOfWeek == DayOfWeek.Saturday &&
    saturday.StartUtc.TimeOfDay == weekday.StartUtc.TimeOfDay &&
    saturday.EndUtc.TimeOfDay == weekday.EndUtc.TimeOfDay);
var customHours = new AgendaWorkHours(new TimeOnly(8, 17), new TimeOnly(9, 42));
var customTimeline = AgendaTimelineLayout.Build([], utcDay, utc, customHours);
Check("Custom time ruler labels its opening and aligns its remaining ticks to wall-clock time",
    customTimeline.DurationMinutes == 85 &&
    customTimeline.Ticks.First() is { Minute: 0, Label: "08:17" } &&
    customTimeline.Ticks.Any(tick => tick is { Minute: 13, Label: null }) &&
    customTimeline.Ticks.Any(tick => tick is { Minute: 43, Label: "09:00" }) &&
    customTimeline.Ticks.Any(tick => tick is { Minute: 73, Label: null }));
var fullCustomTimeline = AgendaTimelineLayout.Build([], utcDay, utc, customHours, showFullDay: true);
Check("Full timeline shades custom minute boundaries and retains the full-day ruler",
    fullCustomTimeline.NonWorkingBands is
        [{ StartMinute: 0, EndMinute: 497 }, { StartMinute: 582, EndMinute: 1440 }] &&
    fullCustomTimeline.Ticks.First() is { Minute: 0, Label: "00:00" });
var transitionHours = new AgendaWorkHours(new TimeOnly(1, 15), new TimeOnly(4, 45));
var workFallTimeline = AgendaTimelineLayout.Build([dst], fallBackDay, timeZone, transitionHours);
Check("Work window preserves the extra elapsed hour and matches actual meeting position on rollback",
    workFallTimeline.DurationMinutes == 270 &&
    workFallTimeline.Blocks.Single() is { StartMinute: 90, EndMinute: 120 } &&
    workFallTimeline.Ticks.Where(tick => tick.Label == "02:00").Select(tick => tick.Minute)
        .SequenceEqual(new[] { 45d, 105d }));
var repeatedOpening = new AgendaWorkHours(new TimeOnly(2, 0), new TimeOnly(2, 45));
var firstFold = new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc);
var secondFold = firstFold.AddHours(1);
var repeatedClosing = secondFold.AddMinutes(15);
var repeatedWorkTimeline = AgendaTimelineLayout.Build([
    Item("second fold", secondFold, secondFold.AddMinutes(10)),
    Item("closing instant", repeatedClosing, repeatedClosing),
    Item("first fold", firstFold, firstFold.AddMinutes(10))
], fallBackDay, timeZone, repeatedOpening);
Check("An ambiguous work interval runs continuously and includes both instances of a repeated hour",
    repeatedWorkTimeline is { DurationMinutes: 105, HiddenAppointments: 1 } &&
    repeatedWorkTimeline.EndUtc == repeatedClosing &&
    repeatedWorkTimeline.Blocks.Select(block => block.StartMinute).SequenceEqual(new[] { 30d, 90d }));
var fullRepeatedTimeline = AgendaTimelineLayout.Build([], fallBackDay, timeZone, repeatedOpening, showFullDay: true);
Check("Full timeline leaves the repeated work interval unshaded in both clock occurrences",
    fullRepeatedTimeline.NonWorkingBands is
        [{ StartMinute: 0, EndMinute: 120 }, { StartMinute: 225, EndMinute: 1500 }]);
var skippedWorkHours = new AgendaWorkHours(new TimeOnly(2, 15), new TimeOnly(2, 45));
var fullSkippedTimeline = AgendaTimelineLayout.Build([], new DateTime(2026, 3, 29), timeZone, skippedWorkHours,
    showFullDay: true);
Check("Full timeline shades the entire day when a spring-forward jump skips the whole work window",
    fullSkippedTimeline.NonWorkingBands is [{ StartMinute: 0, EndMinute: 1380 }]);
var nearMidnight = TimeZoneInfo.CreateCustomTimeZone("Late calendar day", TimeSpan.Zero,
    "Late calendar day", "Standard", "Daylight",
    [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31),
        TimeSpan.FromHours(1),
        TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1), 3, 1),
        TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 30, 0), 11, 1))]);
var lastWorkDay = new DateTime(2026, 10, 31);
var beforeMidnight = new AgendaWorkHours(new TimeOnly(23, 0), new TimeOnly(23, 45));
var nearMidnightTimeline = AgendaTimelineLayout.Build([], lastWorkDay, nearMidnight, beforeMidnight);
var lastPossibleClose = AgendaLayout.WallTimeToUtc(lastWorkDay.AddHours(23).AddMinutes(45),
    nearMidnight, useLastOccurrence: true);
Check("An ambiguous working-hours closing cannot extend beyond the displayed day",
    nearMidnightTimeline.EndUtc == AgendaLayout.DayBoundsUtc(lastWorkDay, nearMidnight).End &&
    nearMidnightTimeline.EndUtc < lastPossibleClose && nearMidnightTimeline.DurationMinutes > 0);
var workSpringTimeline = AgendaTimelineLayout.Build(
    [], new DateTime(2026, 3, 29), timeZone, transitionHours);
Check("Work window skips a nonexistent spring-forward hour",
    workSpringTimeline.DurationMinutes == 150 &&
    workSpringTimeline.Ticks.Any(tick => tick is { Minute: 45, Label: "03:00" }) &&
    !workSpringTimeline.Ticks.Any(tick => tick.Label?.StartsWith("02:") == true));

var defaultLunch = AgendaLunchBreak.Default;
Check("Default lunch break is 13:00 through 14:00",
    defaultLunch.IsValid && defaultLunch.Start == new TimeOnly(13, 0) &&
    defaultLunch.End == new TimeOnly(14, 0));
var lunchHours = new AgendaLunchBreak(new TimeOnly(12, 17), new TimeOnly(13, 43));
var lunchMeeting = Timed("meeting during lunch", 755, 795);
var fullLunchTimeline = AgendaTimelineLayout.Build([lunchMeeting], utcDay, utc, lunchBreak: lunchHours);
var workLunchTimeline = AgendaTimelineLayout.BuildForDay([lunchMeeting], utcDay, utc, standardHours, lunchHours);
Check("Lunch shading uses exact minutes and preserves appointments in both timeline views",
    fullLunchTimeline.LunchBreak is { StartMinute: 737, EndMinute: 823 } &&
    fullLunchTimeline.Blocks.Single() is { StartMinute: 755, EndMinute: 795 } &&
    workLunchTimeline.LunchBreak is { StartMinute: 197, EndMinute: 283 } &&
    workLunchTimeline.Blocks.Single() is { StartMinute: 215, EndMinute: 255 } &&
    workLunchTimeline.HiddenAppointments == 0);
var shortWorkHours = new AgendaWorkHours(new TimeOnly(12, 30), new TimeOnly(13, 30));
var clippedLunch = AgendaTimelineLayout.Build([], utcDay, utc, shortWorkHours, lunchHours);
var outsideLunch = AgendaTimelineLayout.Build([], utcDay, utc, customHours, lunchHours);
Check("Lunch shading is clipped to the work window and omitted when there is no overlap",
    clippedLunch.LunchBreak is { StartMinute: 0, EndMinute: 60 } && outsideLunch.LunchBreak is null);
var transitionLunch = new AgendaLunchBreak(new TimeOnly(2, 15), new TimeOnly(2, 45));
var fallLunch = AgendaTimelineLayout.Build([], fallBackDay, timeZone, transitionHours, transitionLunch);
var springLunch = AgendaTimelineLayout.Build([], new DateTime(2026, 3, 29), timeZone, transitionHours, transitionLunch);
Check("Lunch shading spans the repeated hour and omits the skipped hour",
    fallLunch.LunchBreak is { StartMinute: 60, EndMinute: 150 } && springLunch.LunchBreak is null);

var trueConf = new AgendaPreferences { TrueConfServer = "video.example.org" };
var standardMeeting = new Uri("https://video.example.org/c/abc123");
Check("TrueConf uses documented protocol for explicitly configured server",
    ConferenceLaunch.TrueConfTarget(standardMeeting, trueConf) == @"trueconf:\c\abc123@video.example.org%23vcs");
foreach (string unsafeLink in new[] {
    "https://video.example.org.evil.example/c/123", "https://video.example.org/c/123?token=x",
    "https://video.example.org/c/123#fragment", "https://video.example.org/c/a%2Fb",
    "https://video.example.org:8443/c/123", "https://video.example.org/a/../c/123",
    "https://user@video.example.org/c/123", "https://video.example.org/c/123/extra",
    "https://video.example.org/123", "https://video.example.org/c/abc&force=1" })
    Check("Browser fallback for unsupported invitation: " + unsafeLink,
        ConferenceLaunch.TrueConfTarget(new Uri(unsafeLink), trueConf) is null);
Check("Short numeric links require explicit opt-in", ConferenceLaunch.TrueConfTarget(
    new Uri("https://video.example.org/123"), trueConf with { TrueConfShortLinks = true }) == @"trueconf:\c\123@video.example.org%23vcs");
Check("Disabled or unconfigured TrueConf always uses browser",
    ConferenceLaunch.TrueConfTarget(standardMeeting, trueConf with { PreferTrueConf = false }) is null &&
    ConferenceLaunch.TrueConfTarget(standardMeeting, new AgendaPreferences()) is null);
var multi = new AgendaPreferences
{
    TrueConfServer = "legacy.example.org",
    TrueConfShortLinks = true,
    ConferenceDomains = ["meet.google.com"],
    TrueConfServers = [new("video.example.org", "Org A", true), new("remote.example.org", "Org B", false)]
};
Check("Same conference ID resolves independently for different organizations",
    ConferenceLaunch.TrueConfTarget(new Uri("https://video.example.org/c/123"), multi) == @"trueconf:\c\123@video.example.org%23vcs" &&
    ConferenceLaunch.TrueConfTarget(new Uri("https://remote.example.org/c/123"), multi) == @"trueconf:\c\123@remote.example.org%23vcs");
Check("Short numeric links are enabled independently and never applied to another organization",
    ConferenceLaunch.TrueConfTarget(new Uri("https://video.example.org/123"), multi) == @"trueconf:\c\123@video.example.org%23vcs" &&
    ConferenceLaunch.TrueConfTarget(new Uri("https://remote.example.org/123"), multi) is null);
Check("The server list overrides legacy scalar and never guesses a host",
    ConferenceLaunch.TrueConfTarget(new Uri("https://legacy.example.org/c/123"), multi) is null &&
    ConferenceLaunch.TrueConfTarget(new Uri("https://sub.remote.example.org/c/123"), multi) is null &&
    ConferenceLaunch.TrueConfTarget(new Uri("https://remote.example.org.evil.example/c/123"), multi) is null &&
    ConferenceLaunch.TrueConfTarget(new Uri("https://remote.example.org/c/123?token=x"), multi) is null);
Check("Explicit empty server list cannot resurrect an old host",
    ConferenceLaunch.TrueConfTarget(new Uri("https://legacy.example.org/c/123"), multi with { TrueConfServers = [] }) is null);
Check("Configured servers extend discovery without altering manual domains",
    multi.EffectiveConferenceDomains.SequenceEqual(["meet.google.com", "video.example.org", "remote.example.org"]) &&
    multi.ConferenceDomains.SequenceEqual(["meet.google.com"]) &&
    MeetingBodyLink.Find("Подключиться https://remote.example.org/c/123", multi.EffectiveConferenceDomains)?.IdnHost == "remote.example.org");
Check("Removing an organization removes only its automatic domain",
    (multi with { TrueConfServers = [multi.TrueConfServers![0]] }).EffectiveConferenceDomains.SequenceEqual(["meet.google.com", "video.example.org"]));
var aliases = multi with {
    ConferenceDomains = ["meet.google.com", "video.example.org"],
    ConferenceOwners = [new("MEET.GOOGLE.COM", "  Example   partner "), new("video.example.org", "Unused name")]
};
Check("Conference button uses an exact normalized owner, not a suffix or a URL path",
    aliases.ConferenceLabel(new Uri("https://MEET.GOOGLE.COM/abc")) == "Открыть ВКС с Example partner" &&
    aliases.ConferenceLabel(new Uri("https://meet.google.com.evil.example/abc")) == "Открыть ВКС" &&
    aliases.ConferenceLabel(new Uri("https://sub.meet.google.com/abc")) == "Открыть ВКС");
Check("TrueConf organization is the authoritative label regardless of launch mode",
    (aliases with { PreferTrueConf = false }).ConferenceLabel(standardMeeting) == "Открыть ВКС с Org A" &&
    aliases.ConferenceLabel(new Uri("https://remote.example.org/c/123")) == "Открыть ВКС с Org B");
Check("Empty and unknown owners keep the generic button",
    new AgendaPreferences().ConferenceLabel(standardMeeting) == "Открыть ВКС" &&
    (aliases with { ConferenceDomains = [] }).ConferenceLabel(new Uri("https://meet.google.com/abc")) == "Открыть ВКС");
var attempted = new List<string>();
Check("Fallback for second organization preserves exact original link",
    ConferenceLaunch.Open(new Uri("https://remote.example.org/c/123"), multi,
        target => { attempted.Add(target); return attempted.Count == 2; }) &&
    attempted.SequenceEqual([@"trueconf:\c\123@remote.example.org%23vcs", "https://remote.example.org/c/123"]));
attempted.Clear();
Check("Missing native handler falls back to original link", ConferenceLaunch.Open(standardMeeting, trueConf,
    target => { attempted.Add(target); return attempted.Count == 2; }) &&
    attempted.SequenceEqual(new[] { @"trueconf:\c\abc123@video.example.org%23vcs", standardMeeting.OriginalString }));
attempted.Clear();
Check("Successful native handoff never opens browser", ConferenceLaunch.Open(standardMeeting, trueConf,
    target => { attempted.Add(target); return true; }) && attempted.Count == 1 && attempted[0].StartsWith("trueconf:"));

var jitsiMeeting = new Uri("https://meet.jit.si/Example_Room-1");
Check("Jitsi uses host-qualified documented deep link", ConferenceLaunch.NativeTarget(jitsiMeeting,
    new AgendaPreferences()) == "jitsi-meet://meet.jit.si/Example_Room-1");
Check("Jitsi browser preference suppresses native launch", ConferenceLaunch.NativeTarget(jitsiMeeting,
    new AgendaPreferences { PreferJitsi = false }) is null);
foreach (string link in new[] { "https://meet.jit.si.evil.example/Room", "https://meet.jit.si/Room?jwt=secret",
    "https://meet.jit.si/Room#config.startWithAudioMuted=true", "https://meet.jit.si/Room%2FExtra",
    "https://meet.jit.si:8443/Room", "https://user@meet.jit.si/Room", "https://meet.jit.si/a/../Room",
    "http://meet.jit.si/Room", "https://meet.jit.si/Room/extra", "https://meet.jit.si/http-bind",
    "https://my.mts-link.ru/123/456", "https://events.webinar.ru/123/456", "https://telemost.yandex.ru/j/123",
    "https://meet.google.com/abc-defg-hij", "https://vcs.imind.ru/#join:123" })
    Check("Preserve original URL: " + link, ConferenceLaunch.NativeTarget(new Uri(link), new AgendaPreferences()) is null);
attempted.Clear();
Check("Jitsi missing handler uses original HTTPS URL", ConferenceLaunch.Open(jitsiMeeting, new AgendaPreferences(),
    target => { attempted.Add(target); return attempted.Count == 2; }) &&
    attempted.SequenceEqual(new[] { "jitsi-meet://meet.jit.si/Example_Room-1", jitsiMeeting.OriginalString }));
attempted.Clear();
Check("Jitsi successful handoff does not open web", ConferenceLaunch.Open(jitsiMeeting, new AgendaPreferences(),
    target => { attempted.Add(target); return true; }) && attempted.Count == 1 && attempted[0].StartsWith("jitsi-meet:"));

var settingsDirectory = Directory.CreateTempSubdirectory("nikas-agenda-checks-");
try
{
    CheckSettings(Path.Combine(settingsDirectory.FullName, "settings.json"));
}
finally
{
    settingsDirectory.Delete(recursive: true);
}

CompletionChecks.Run(Check, AgendaLayout.HasEnded);
AgendaDayStatisticsChecks.Run(Check);
MeetingTransitionChecks.Run(Check);
TrayMeetingStatusChecks.Run(Check);
MeetingReminderChecks.Run(Check);
MeetingReminderSoundChecks.Run(Check);
MeetingLinkChecks.Run(Check);
CalendarCacheChecks.Run((value, name) => Check(name, value));
Console.WriteLine($"Summary: {passed} checks passed");

void CheckSettings(string settings)
{
    var legacy = settings + ".legacy";
    new AgendaPreferences { Width = 830, Side = DockSide.Left }.Save(legacy);
    Check("Upgrade reads the old settings when the new file does not exist",
        AgendaPreferences.Load(settings, legacy) is { Width: 830, Side: DockSide.Left });
    new AgendaPreferences { Width = 910, Side = DockSide.Right }.Save(settings);
    Check("New settings take precedence and preserve the old profile",
        AgendaPreferences.Load(settings, legacy) is { Width: 910, Side: DockSide.Right } &&
        AgendaPreferences.Load(legacy) is { Width: 830, Side: DockSide.Left });
    File.Delete(settings);
    var defaults = AgendaPreferences.Load(settings);
    Check("Defaults for missing settings", defaults is
        { Width: 376, Height: 704, MonitorDeviceName: null, ViewMode: AgendaViewMode.Timeline,
          Appearance: AgendaAppearance.NikaS, ColorMode: AgendaColorMode.System,
          CalendarScale: 100, SettingsWidth: 0, SettingsHeight: 0 });
    Check("Default reminders use primary bottom-right placement, silence and phases 15, 5 and 1",
        defaults.Reminders == AgendaReminderPreferences.Default && defaults.Reminders.FirstMinutes == 15 &&
        defaults.Reminders.SecondMinutes == 5 && AgendaReminderPreferences.LastMinutes == 1);
    Check("Missing settings use default work and lunch hours",
        defaults.WorkHours == standardHours && defaults.LunchBreak == defaultLunch);
    Check("Missing settings include only six generic conference services",
        defaults.ConferenceDomains.SequenceEqual(new[] { "meet.google.com", "vcs.imind.ru", "my.mts-link.ru",
            "events.webinar.ru", "telemost.yandex.ru", "meet.jit.si" }));
    var preferences = new AgendaPreferences { Mode = DockMode.AutoHide, Side = DockSide.Left, Width = 830, Height = 920, Rows = 2, BackgroundOpacity = 0.6, MonitorDeviceName = "beta002-monitor" };
    preferences.Save(settings);
    Check("Round trip all preferences including screen and height", RestoredMatches(preferences));
    var listPreferences = preferences with { ViewMode = AgendaViewMode.List };
    listPreferences.Save(settings);
    Check("List view survives saving and loading", RestoredMatches(listPreferences));
    var workPreferences = preferences with
    {
        ViewMode = AgendaViewMode.WorkHours, WorkHours = customHours, LunchBreak = lunchHours
    };
    workPreferences.Save(settings);
    Check("Work-hours mode and custom work and lunch times survive saving and loading",
        RestoredMatches(workPreferences));
    var classicPreferences = workPreferences with { Appearance = AgendaAppearance.Classic };
    classicPreferences.Save(settings);
    Check("Classic appearance survives saving and preserves unrelated settings",
        RestoredMatches(classicPreferences));
    foreach (var colorMode in Enum.GetValues<AgendaColorMode>())
    {
        var themedPreferences = classicPreferences with { ColorMode = colorMode };
        themedPreferences.Save(settings);
        Check($"Color mode {colorMode} survives saving independently of appearance", RestoredMatches(themedPreferences));
    }
    (classicPreferences with { ColorMode = (AgendaColorMode)55 }).Save(settings);
    Check("Unsupported color mode falls back to Windows settings", RestoredMatches(classicPreferences));
    var savedWindow = classicPreferences with
    {
        CalendarScale = 125, SettingsWidth = 720, SettingsHeight = 600,
        SettingsLocation = new AgendaWindowLocation("geometry-monitor", 53, 146)
    };
    savedWindow.Save(settings);
    Check("The calendar scale and settings window geometry survive independently of panel bounds",
        RestoredMatches(savedWindow));
    (savedWindow with { CalendarScale = 97, SettingsWidth = -1, SettingsHeight = int.MaxValue,
        SettingsLocation = savedWindow.SettingsLocation!.Value with { Left = -10, Top = int.MaxValue } }).Save(settings);
    Check("Unsupported scale and out-of-range settings bounds normalize safely",
        RestoredMatches(savedWindow with { CalendarScale = 100, SettingsWidth = 0, SettingsHeight = 4096,
            SettingsLocation = savedWindow.SettingsLocation!.Value with { Left = 0, Top = 65535 } }));
    File.WriteAllText(settings, "{\"SettingsZoom\":150,\"SettingsWidth\":640,\"SettingsHeight\":470}");
    Check("Legacy settings window zoom does not change the calendar scale on upgrade",
        AgendaPreferences.Load(settings) is { CalendarScale: 100, SettingsWidth: 640, SettingsHeight: 470, SettingsLocation: null });
    (classicPreferences with { Appearance = (AgendaAppearance)55 }).Save(settings);
    Check("Unsupported appearance normalizes without resetting unrelated settings",
        RestoredMatches(classicPreferences with { Appearance = AgendaAppearance.NikaS }));
    File.WriteAllText(settings, "{\"ViewMode\":1,\"Rows\":2}");
    Check("Beta005 settings retain the existing view and receive default work and lunch hours",
        AgendaPreferences.Load(settings) is { ViewMode: AgendaViewMode.List, Rows: 2, ColorMode: AgendaColorMode.System,
            CalendarScale: 100, SettingsWidth: 0, SettingsHeight: 0 } oldSettings &&
        oldSettings.WorkHours == standardHours && oldSettings.LunchBreak == defaultLunch &&
        oldSettings.ConferenceDomains.SequenceEqual(defaults.ConferenceDomains));
    Check("Existing settings inherit the default reminder choices",
        AgendaPreferences.Load(settings).Reminders == AgendaReminderPreferences.Default);
    var customReminders = preferences with
    {
        Reminders = new AgendaReminderPreferences(1440, 60, "reminder-display", AgendaReminderCorner.TopLeft,
            AgendaReminderSound.WaveFile, Path.GetFullPath("reminder.wav"))
    };
    customReminders.Save(settings);
    Check("Reminder phases, placement and WAV settings round trip", RestoredMatches(customReminders));
    (customReminders with { Reminders = customReminders.Reminders with { FirstMinutes = 2, SecondMinutes = 2,
        Corner = (AgendaReminderCorner)99 } }).Save(settings);
    Check("Invalid reminder phases and corner normalize without replacing other choices",
        RestoredMatches(customReminders with { Reminders = customReminders.Reminders with
        { FirstMinutes = 15, SecondMinutes = 5, Corner = AgendaReminderCorner.BottomRight } }));
    var nativePreferences = preferences with { TrueConfServer = "video.example.org", PreferTrueConf = false, TrueConfShortLinks = true, PreferJitsi = false };
    nativePreferences.Save(settings);
    Check("TrueConf preferences survive save and load", RestoredMatches(nativePreferences));
    var migrated = AgendaPreferences.Load(settings);
    Check("Legacy single-server preferences migrate to the server list with the short-link policy intact",
        migrated.TrueConfServers is [{ Host: "video.example.org", ShortLinks: true }] &&
        migrated.ConfiguredTrueConfServers[0].Organization == "");
    var multiPreferences = nativePreferences with { TrueConfServers =
        [new("video.example.org", "First organization", true), new("remote.example.org", "Second organization", false)] };
    multiPreferences.Save(settings);
    Check("Two organization records and separate short-link choices survive save/load",
        RestoredMatches(multiPreferences));
    (multiPreferences with { TrueConfServers = [] }).Save(settings);
    Check("Explicit empty list survives persistence despite previous scalar host",
        AgendaPreferences.Load(settings).ConfiguredTrueConfServers.Length == 0);
    (nativePreferences with { TrueConfServer = "https://video.example.org/c/123" }).Save(settings);
    Check("Invalid stored TrueConf server is cleared", RestoredMatches(nativePreferences with { TrueConfServer = "" }));
    var customDomains = preferences with { ConferenceDomains = ["video.example.org", "tc.meetings.example"] };
    customDomains.Save(settings);
    Check("A saved conference list retains custom entries and leaves removed starter domains absent",
        RestoredMatches(customDomains));
    var namedDomains = customDomains with { ConferenceOwners =
        [new("VIDEO.EXAMPLE.ORG", "  Example partner "), new("removed.example.org", "Removed"), new("tc.meetings.example", " ")] };
    namedDomains.Save(settings);
    var restoredOwners = AgendaPreferences.Load(settings);
    Check("Owner labels round trip and stale or empty entries are removed",
        restoredOwners.ConferenceDomains.SequenceEqual(customDomains.ConferenceDomains) &&
        restoredOwners.ConferenceOwners.SequenceEqual([new ConferenceOwner("video.example.org", "Example partner")]));
    File.WriteAllText(settings, "{\"ConferenceDomains\":[\"video.example.org\"]}");
    var legacyDomains = AgendaPreferences.Load(settings);
    Check("Legacy domain-only settings stay intact with no fabricated owners",
        legacyDomains.ConferenceDomains.SequenceEqual(["video.example.org"]) &&
        legacyDomains.ConferenceOwners.Length == 0 &&
        legacyDomains.ConferenceLabel(new Uri("https://video.example.org/c/123")) == "Открыть ВКС");
    var emptiedDomains = preferences with { ConferenceDomains = [] };
    emptiedDomains.Save(settings);
    Check("An explicitly emptied conference domain list stays empty after saving and loading",
        RestoredMatches(emptiedDomains));
    var reversedHours = new AgendaWorkHours(new TimeOnly(18, 0), new TimeOnly(9, 0));
    (workPreferences with { WorkHours = reversedHours }).Save(settings);
    Check("Reversed stored boundaries normalize without resetting unrelated settings or selected mode",
        !reversedHours.IsValid && RestoredMatches(workPreferences with { WorkHours = standardHours }));
    var reversedLunch = new AgendaLunchBreak(new TimeOnly(14, 0), new TimeOnly(13, 0));
    (workPreferences with { LunchBreak = reversedLunch }).Save(settings);
    Check("Invalid lunch boundaries normalize without resetting unrelated settings or selected mode",
        !reversedLunch.IsValid && RestoredMatches(workPreferences with { LunchBreak = defaultLunch }));
    Check("Equal boundaries are invalid", !(new AgendaWorkHours(new TimeOnly(10, 0), new TimeOnly(10, 0))).IsValid);
    File.WriteAllText(settings, "{\"Mode\":1,\"Side\":0,\"Width\":640,\"Rows\":2,\"BackgroundOpacity\":0.71}");
    Check("Migration preserves old preferences and defaults to the NikaS timeline", AgendaPreferences.Load(settings) is
    {
        Mode: DockMode.AutoHide, Side: DockSide.Left, Width: 640, Height: 704, Rows: 2,
        BackgroundOpacity: 0.71, MonitorDeviceName: null, ViewMode: AgendaViewMode.Timeline,
        Appearance: AgendaAppearance.NikaS
    });
    File.WriteAllText(settings, "{broken}");
    Check("Recover from malformed JSON", RestoredMatches(new AgendaPreferences()));
    File.WriteAllText(settings, "{\"Mode\":55,\"Side\":55,\"Width\":5000,\"Height\":0,\"Rows\":0,\"BackgroundOpacity\":0,\"MonitorDeviceName\":\" \",\"ViewMode\":55}");
    Check("Clamp dimensions and normalize unsupported enums and blank screen keys",
        AgendaPreferences.Load(settings) is
        {
            Mode: DockMode.Pinned, Side: DockSide.Right, Width: 1500, Height: 280, Rows: 1,
            BackgroundOpacity: 0.35, MonitorDeviceName: null, ViewMode: AgendaViewMode.Timeline
        });

    bool RestoredMatches(AgendaPreferences expected)
    {
        var restored = AgendaPreferences.Load(settings);
        return restored.ConferenceDomains.SequenceEqual(expected.ConferenceDomains) &&
            restored.ConfiguredTrueConfServers.SequenceEqual(expected.ConfiguredTrueConfServers) &&
            restored.ConfiguredConferenceOwners.SequenceEqual(expected.ConfiguredConferenceOwners) &&
            restored with { ConferenceDomains = expected.ConferenceDomains, TrueConfServers = expected.TrueConfServers, ConferenceOwners = expected.ConferenceOwners } == expected;
    }
}
