using System.Diagnostics;
using System.Globalization;
using OutlookAgenda;

if (args is [OutlookWorker.Argument])
    return OutlookWorker.Run();

var count = 0;
void Check(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException(name);
    count++;
    Console.WriteLine($"PASS {name}");
}

static bool HasStopped(int processId)
{
    try
    {
        using var worker = Process.GetProcessById(processId);
        return worker.HasExited;
    }
    catch (ArgumentException)
    {
        return true;
    }
}

var start = OutlookCalendar.Expected.StartUtc.Date;
var finish = start.AddDays(1);
using var client = new OutlookWorkerClient();
var result = await client.ReadAsync(start, finish, OutlookCalendar.ExpectedConferenceDomains);
Check(result is { SkippedItems: 2 } && result.Appointments.Single() == OutlookCalendar.Expected,
    "Outlook response preserves UTC dates, Unicode, category, occurrence identifiers, and the conference link");
Check(result.Appointments.Single().GetMeetingLink()?.AbsoluteUri == OutlookCalendar.Expected.ConferenceUrl,
    "Configured conference domains and the resulting link survive the worker JSON round-trip");
var legacyResult = await client.ReadAsync(start, finish);
Check(legacyResult.Appointments.Single().GetMeetingLink() is null,
    "A worker request without a domain list produces no description link");

await client.OpenAsync(result.Appointments.Single());
Check(true, "Recurrence identifiers survive the open request");
await client.OpenAsync(OutlookCalendar.Expected with { EntryId = "open-series" }, openSeries: true);
Check(true, "The worker receives the command to open the full series");

try
{
    await client.OpenAsync(OutlookCalendar.Expected with { EntryId = "invalid" });
    Check(false, "Expected Outlook open to fail");
}
catch (InvalidOperationException error)
{
    Check(error.Message == "Сбой открытия выбранной встречи.", "Open failure message reaches the panel");
}

var marker = Path.Combine(Path.GetTempPath(), $"NikaS.OutlookWorkerChecks.{Guid.NewGuid():N}.pid");
Environment.SetEnvironmentVariable(OutlookCalendar.MarkerVariable, marker);
try
{
    using var limitedClient = new OutlookWorkerClient(TimeSpan.FromSeconds(5));
    var started = Stopwatch.StartNew();
    try
    {
        await limitedClient.ReadAsync(start.AddDays(1), finish.AddDays(1));
        Check(false, "Expected a hung Outlook read to time out");
    }
    catch (TimeoutException)
    {
        Check(started.Elapsed < TimeSpan.FromSeconds(10), "Hung Outlook read has a finite deadline");
    }

    Check(File.Exists(marker), "The Outlook worker started the blocked operation");
    var workerId = int.Parse(await File.ReadAllTextAsync(marker), CultureInfo.InvariantCulture);
    Check(HasStopped(workerId), "Timed-out Outlook worker was terminated and reaped");
    Check((await limitedClient.ReadAsync(start, finish, OutlookCalendar.ExpectedConferenceDomains)).Appointments.Single() ==
        OutlookCalendar.Expected,
        "The next read recovers in a new worker");

    File.Delete(marker);
    using var closingClient = new OutlookWorkerClient();
    var open = closingClient.OpenAsync(OutlookCalendar.Expected with { EntryId = "blocked-open" });
    var waitForWorker = Stopwatch.StartNew();
    while (!File.Exists(marker) && waitForWorker.Elapsed < TimeSpan.FromSeconds(10))
        await Task.Delay(25);
    Check(File.Exists(marker), "The Outlook worker started the blocked open");
    workerId = int.Parse(await File.ReadAllTextAsync(marker), CultureInfo.InvariantCulture);
    using var blockedWorker = Process.GetProcessById(workerId);
    closingClient.Dispose();
    await blockedWorker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
    Check(blockedWorker.HasExited, "Disposing the panel client terminates the worker before waiting for the open");
    try
    {
        await open.WaitAsync(TimeSpan.FromSeconds(5));
        Check(false, "Expected disposing the panel client to cancel an active open");
    }
    catch (OperationCanceledException)
    {
        Check(true, "Closing the panel cancels the active open");
    }

}
finally
{
    Environment.SetEnvironmentVariable(OutlookCalendar.MarkerVariable, null);
    File.Delete(marker);
    File.Delete(marker + ".tmp");
}

Console.WriteLine($"Summary: {count} Outlook worker checks passed");
return 0;
