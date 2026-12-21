using System.Globalization;

namespace OutlookAgenda;

internal sealed class OutlookCalendar : IDisposable
{
    internal const string MarkerVariable = "NIKAS_OUTLOOK_WORKER_TEST_PID";
    internal static IReadOnlyList<string> ExpectedConferenceDomains { get; } = ["tc.meetings.example"];

    internal static CalendarAppointment Expected { get; } = new(
        "test-entry", "test-store", "Обсуждение", "Переговорная №12",
        new DateTime(2026, 12, 8, 11, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 8, 11, 30, 0, DateTimeKind.Utc), IsAllDay: false, IsPrivate: false)
    {
        CategoryColor = 0x00AABB,
        ConferenceUrl = "https://tc.meetings.example/c/12345",
        GlobalId = "test-occurrence",
        IsRecurring = true
    };

    public async Task<CalendarReadResult> ReadAsync(DateTime start, DateTime end, IReadOnlyList<string> conferenceDomains)
    {
        if (start == Expected.StartUtc.Date.AddDays(1))
            await BlockAsync();
        if (start != Expected.StartUtc.Date || end != start.AddDays(1))
            throw new InvalidOperationException("Неверный интервал чтения.");

        var item = conferenceDomains.SequenceEqual(ExpectedConferenceDomains)
            ? Expected : Expected with { ConferenceUrl = string.Empty };
        return new CalendarReadResult([item], SkippedItems: 2);
    }

    public async Task OpenAsync(CalendarAppointment appointment, bool openSeries = false)
    {
        if (appointment.EntryId == "blocked-open")
            await BlockAsync();
        if (appointment.EntryId == "open-series" && openSeries)
            return;
        if (appointment != Expected || openSeries)
            throw new InvalidOperationException("Сбой открытия выбранной встречи.");
    }

    public void Dispose()
    {
    }

    private static Task BlockAsync()
    {
        var marker = Environment.GetEnvironmentVariable(MarkerVariable)!;
        var temporaryMarker = marker + ".tmp";
        File.WriteAllText(temporaryMarker, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        File.Move(temporaryMarker, marker);
        return Task.Delay(Timeout.InfiniteTimeSpan);
    }
}
