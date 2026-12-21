namespace OutlookAgenda;

internal static class AgendaDayStatisticsChecks
{
    public static void Run(Action<string, bool> check)
    {
        var day = new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
        CalendarAppointment Item(string name, int start, int end, bool allDay = false) =>
            new(name, "store", name, "", day.AddMinutes(start), day.AddMinutes(end), allDay, false);

        var ordinary = Item("ordinary", 540, 600);
        var next = Item("next", 600, 660);
        var openDay = new AgendaDayStatistics([ordinary, next], day, TimeZoneInfo.Utc);
        check("Day statistics count ongoing and future meetings at exact ends",
            openDay.Total == 2 && openDay.RemainingAt(day.AddMinutes(539)) == 2 &&
            openDay.RemainingAt(day.AddMinutes(570)) == 2 && openDay.RemainingAt(day.AddMinutes(600)) == 1 &&
            openDay.RemainingAt(day.AddMinutes(660)) == 0);
        check("Adjacent meetings do not create a conflict",
            openDay.Conflicts == 0);

        var invalidItems = new AgendaDayStatistics([
            Item("point", 570, 570), Item("invalid", 580, 565), Item("all day", 0, 1440, true),
            Item("yesterday", -60, 0), Item("tomorrow", 1440, 1500)
        ], day, TimeZoneInfo.Utc);
        check("Statistics omit all-day, zero-length, invalid and out-of-day appointments",
            invalidItems.Total == 0 && invalidItems.Conflicts == 0 && invalidItems.RemainingAt(day) == 0);

        var nested = new AgendaDayStatistics([
            Item("outer", 540, 660), Item("middle", 555, 645), Item("inner", 570, 630)
        ], day, TimeZoneInfo.Utc);
        check("Nested simultaneous meetings form one conflict interval", nested.Conflicts == 1);

        var nextPair = new AgendaDayStatistics([
            Item("holder", 540, 660), Item("first overlap", 555, 600), Item("second overlap", 600, 645)
        ], day, TimeZoneInfo.Utc);
        check("Conflicts with no gap at a shared endpoint count as one interval", nextPair.Conflicts == 1);

        var chain = new AgendaDayStatistics([
            Item("first", 540, 600), Item("second", 570, 630), Item("third", 615, 660)
        ], day, TimeZoneInfo.Utc);
        check("An overlapping chain with an actual gap has two conflict intervals", chain.Conflicts == 2);

        var midnight = new AgendaDayStatistics([
            Item("overnight start", -60, 45), Item("after start", 15, 60),
            Item("overnight end", 1380, 1500), Item("before end", 1410, 1435)
        ], day, TimeZoneInfo.Utc);
        check("Midnight clips both conflicts and the unfinished count to the calendar day",
            midnight.Total == 4 && midnight.Conflicts == 2 && midnight.RemainingAt(day) == 4 &&
            midnight.RemainingAt(day.AddMinutes(1435)) == 1 && midnight.RemainingAt(day.AddDays(1)) == 0);

        var zone = TimeZoneInfo.CreateCustomTimeZone("Agenda statistics test", TimeSpan.FromHours(2), "Test", "Test");
        var nonUtcDay = new AgendaDayStatistics([
            Item("outside local day", -180, -120), Item("inside local day", -135, -105)
        ], day, zone);
        check("Day statistics use the selected local day instead of UTC midnight",
            nonUtcDay.Total == 1 && nonUtcDay.RemainingAt(day.AddMinutes(-115)) == 1);
    }
}
