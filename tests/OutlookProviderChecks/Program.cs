using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OutlookAgenda;

var methods = typeof(OutlookCalendar);
var visit = methods.GetMethod("VisitCalendar", BindingFlags.NonPublic | BindingFlags.Static)!;
var read = methods.GetMethod("ReadAppointment", BindingFlags.NonPublic | BindingFlags.Static)!;
var open = methods.GetMethod("OpenAppointment", BindingFlags.NonPublic | BindingFlags.Static)!;
var openSeries = methods.GetMethod("OpenRecurringSeries", BindingFlags.NonPublic | BindingFlags.Static)!;
var categoryColors = methods.GetNestedType("AppointmentCategoryColors", BindingFlags.NonPublic)!;
var readCategorySeparator = categoryColors.GetMethod("ReadCategorySeparator", BindingFlags.NonPublic | BindingFlags.Static)!;
var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
culture.TextInfo.ListSeparator = ";";
CultureInfo.CurrentCulture = culture;
// The fake Outlook uses the same user-configured separator as the real provider.
var categorySeparator = (string)Call(readCategorySeparator)!;
var range = AgendaLayout.DayBoundsUtc(new DateTime(2026, 11, 1));
var appointments = new List<CalendarAppointment>();
var passed = 0;
const int ObjectNotFound = unchecked((int)0x8004010F);
const string ConferenceUrl = "https://tc.meetings.example/c/12345";
const string InviteBody = "Для доступа через браузер перейдите по ссылке:\t " + ConferenceUrl;
IReadOnlyList<string> allowedConferenceDomains = ["tc.meetings.example"];
IReadOnlyList<string> conferenceDomains = allowedConferenceDomains;

FakeAppointment F(DateTime start, DateTime end, bool isPrivate = false) => new(start, end, isPrivate);
object? Call(MethodInfo method, params object?[] args)
{
    try { return method.Invoke(null, args); }
    catch (TargetInvocationException error) { throw error.InnerException!; }
}

bool Read(object appointment, string storeId, DateTime start, DateTime end, object colors)
{
    appointments.Add((CalendarAppointment)Call(read, appointment, storeId, start, end, colors, conferenceDomains)!);
    return true;
}

var visitorType = visit.GetParameters()[3].ParameterType;
var visitorParameters = visitorType.GetGenericArguments().SkipLast(1).Select(type => Expression.Parameter(type)).ToArray();
var visitor = Expression.Lambda(visitorType,
    Expression.Invoke(Expression.Constant((Func<object, string, DateTime, DateTime, object, bool>)Read), visitorParameters),
    visitorParameters).Compile();

void Assert(bool condition, string what)
{
    if (!condition) throw new InvalidOperationException(what);
    passed++;
}

Assert(OutlookAccess.CalendarWaitMilliseconds == 8000 &&
    OutlookAccess.RefreshInterval(OutlookAccess.BusyMessage) == TimeSpan.FromSeconds(4) &&
    OutlookAccess.RefreshInterval(null) == TimeSpan.FromSeconds(45) &&
    OutlookAccess.RefreshInterval("other error") == TimeSpan.FromSeconds(45),
    "Contended Outlook access retries shortly without speeding other polling");
if (OperatingSystem.IsWindows())
{
    using (OutlookAccess.Enter("test", 100))
    {
        bool excluded = false;
        var thread = new Thread(() => {
            try { using (OutlookAccess.Enter("test other", 100)) { } }
            catch (TimeoutException) { excluded = true; }
        });
        thread.Start(); thread.Join();
        Assert(excluded, "Outlook operations exclude concurrent client");
    }
    using (OutlookAccess.Enter("test released", 100)) { }
}

var secret = F(range.Start.AddHours(1), range.Start.AddHours(2), isPrivate: true);
secret.AssignedCategories = "PrivateColor";
secret.AssignedBody = InviteBody;
secret.AssignedRequiredAttendees = "Скрытый участник";
secret.AssignedOptionalAttendees = "Скрытый необязательный участник";
secret.AssignedPropertyAccessor = new FakePropertyAccessor(Encoding.UTF8.GetBytes($"<a href='{ConferenceUrl}'>ВКС</a>"));
var zero = F(range.Start, range.Start);
var normal = F(range.Start.AddHours(6), range.Start.AddHours(7));
normal.AssignedCategories = string.Join(categorySeparator + " ", "Unknown", "None", "red", "Blue");
normal.AssignedRequiredAttendees = " Иван   Петров ; ; Мария Соколова; raw@example.test";
normal.AssignedOptionalAttendees = "ИВАН ПЕТРОВ; \"Татьяна Смирнова\" <t@example.test>";
var secondary = F(range.Start.AddHours(8), range.Start.AddHours(9));
secondary.AssignedCategories = string.Join(categorySeparator + " ", "Border failure", "Red");
secondary.RequiredAttendeesError = ObjectNotFound;
secondary.AssignedOptionalAttendees = "Анна Орлова";
var colorError = F(range.Start.AddHours(11), range.Start.AddHours(12));
colorError.CategoriesError = unchecked((int)0x80004005);
var longAttendeeName = new string('Я', 140) + "🙂";
colorError.AssignedRequiredAttendees = string.Join(';',
    new[] { longAttendeeName }.Concat(Enumerable.Range(1, 40).Select(i => $"Участник {i}")));
colorError.OptionalAttendeesError = ObjectNotFound;
var before = F(range.Start.AddMinutes(-60), range.Start);
var after = F(range.End, range.End.AddMinutes(60));
var malformed = F(range.Start.AddMinutes(60), range.Start);
var corrupted = F(range.Start, range.Start.AddMinutes(30));
corrupted.EntryError = unchecked((int)0x8004010F);
var storeCategories = new FakeCategoryCollection([
    new("Red", 1, 0x00332211), new("Blue", 2, 0x00FF0000), new("None", 0, 0x00FFFFFF),
    new("Border failure", 3, 0x00FFFFFF, 0x00BBCCAA) { BorderError = unchecked((int)0x80004005) }
]);
var fakeSession = new FakeSession(new FakeCollection([before, zero, secret, malformed, corrupted, normal, secondary, colorError, after]),
    new FakeStore(storeCategories), new FakeCategoryCollection([new("Red", 1, 0x0000FFFF)]));
var skipped = (int)Call(visit, fakeSession, range.Start, range.End, visitor)!;
Assert(skipped == 2, "Expected two malformed items to be skipped.");
Assert(appointments.Count == 5 && appointments[0].StartUtc == range.Start, "Half-open range or zero duration incorrectly handled.");
Assert(appointments[1].Subject == "Частная встреча" && appointments[1].Location == "" && appointments[1].IsPrivate,
    "Private appointment was not masked.");
Assert(secret.SubjectReads == 0 && secret.LocationReads == 0, "Private Subject/Location getters were invoked.");
Assert(secret.BodyReads == 0 && secret.PropertyAccessorReads == 0 &&
    string.IsNullOrEmpty(appointments[1].ConferenceUrl), "Private appointments read or exposed a description link.");
Assert(appointments[1].CategoryColor is null && secret.CategoriesReads == 0, "Private category data was accessed or exposed.");
Assert(appointments[1].Attendees.Count == 0 && secret.RequiredAttendeesReads == 0 && secret.OptionalAttendeesReads == 0,
    "Private attendee properties were read or exposed.");
Assert(appointments[2].Attendees.SequenceEqual(["Иван Петров", "Мария Соколова", "Татьяна Смирнова"]),
    "Required and optional display names lost their order, were duplicated, or exposed an address.");
Assert(appointments[3].Attendees.SequenceEqual(["Анна Орлова"]),
    "An unavailable required attendee list hid the optional attendees or appointment.");
Assert(appointments[4].Attendees.Count == 41 && appointments[4].Attendees[0] == longAttendeeName &&
       appointments[4].Attendees[^1] == "Участник 40",
    "A long attendee name or a large attendee list was truncated.");
string appointmentJson = JsonSerializer.Serialize(appointments[2]);
Assert(JsonSerializer.Deserialize<CalendarAppointment>(appointmentJson) == appointments[2],
    "Worker JSON did not preserve attendee names or appointment value equality.");
Assert((appointments[2] with { Attendees = ["Имя изменилось"] }) != appointments[2],
    "Appointment equality ignored changed attendees.");
var legacyAppointment = JsonNode.Parse(appointmentJson)!.AsObject();
legacyAppointment.Remove(nameof(CalendarAppointment.Attendees));
Assert(legacyAppointment.Deserialize<CalendarAppointment>()?.Attendees.Count == 0,
    "Worker JSON without attendees must still load with an empty list.");
Assert(appointments[2].CategoryColor == 0x112233, "Wrong first known colored category, store palette, or COLORREF conversion.");
Assert(appointments[3].CategoryColor == 0xAACCBB, "Wrong fill fallback color when border is unavailable.");
Assert(appointments[4].CategoryColor is null, "Unreadable optional category failed or gained a color.");
Assert(storeCategories.CountReads == 1 && fakeSession.CategoryReads == 0 && fakeSession.StoreReads == 1,
    "Store palette load is not lazy/once or fell through to session.");
Assert(normal.StartReads == 1 && normal.EndReads == 1, "COM timestamps were read multiple times.");
var fallbackSession = new FakeSession(new FakeCollection([normal]), new FakeStore(null),
    new FakeCategoryCollection([new("Red", 1, 0x0000FFFF)]));
Call(visit, fallbackSession, range.Start, range.End, visitor);
Assert(appointments[^1].CategoryColor == 0xFFFF00 && fallbackSession.CategoryReads == 1, "Session palette fallback was not used.");
var privateSession = new FakeSession(new FakeCollection([secret]), new FakeStore(storeCategories));
Call(visit, privateSession, range.Start, range.End, visitor);
Assert(privateSession.StoreReads == 0 && privateSession.CategoryReads == 0, "Private items triggered palette lookup.");

var browserInvite = F(range.Start.AddHours(2), range.Start.AddHours(3));
browserInvite.AssignedLocation = "ВКС";
browserInvite.AssignedBody = InviteBody;
var htmlInvite = F(range.Start.AddHours(3), range.Start.AddHours(4));
htmlInvite.AssignedLocation = "ВКС";
htmlInvite.AssignedBody = "Материалы встречи https://docs.example/outline";
var htmlAccessor = new FakePropertyAccessor(Encoding.UTF8.GetBytes(
    $"<p>Для доступа через браузер перейдите по ссылке: <a href='{ConferenceUrl}'>Подключиться</a></p>"));
htmlInvite.AssignedPropertyAccessor = htmlAccessor;
var explicitLocation = F(range.Start.AddHours(4), range.Start.AddHours(5));
explicitLocation.AssignedLocation = "https://explicit-video.example/room";
explicitLocation.AssignedBody = InviteBody;
explicitLocation.AssignedPropertyAccessor = htmlAccessor;
var missingDescription = F(range.Start.AddHours(5), range.Start.AddHours(6));
missingDescription.AssignedLocation = "Переговорная";
missingDescription.BodyError = ObjectNotFound;
var firstConference = appointments.Count;
var conferenceSkips = (int)Call(visit, new FakeSession(new FakeCollection([
    browserInvite, htmlInvite, explicitLocation, missingDescription])), range.Start, range.End, visitor)!;
var visibleInvites = appointments.Skip(firstConference).ToArray();
Assert(conferenceSkips == 0 && visibleInvites.Length == 4,
    "An unavailable optional description must not remove an appointment.");
Assert(visibleInvites[0].Location == "ВКС" && visibleInvites[0].GetMeetingLink()?.AbsoluteUri == ConferenceUrl &&
    browserInvite.BodyReads == 1,
    "The provider did not recognize the browser invitation in the description.");
Assert(visibleInvites[1].GetMeetingLink()?.AbsoluteUri == ConferenceUrl &&
    htmlInvite.PropertyAccessorReads == 1 && htmlAccessor.Reads == 1,
    "The provider did not fall back to the HTML anchor from Outlook's binary HTML property.");
Assert(visibleInvites[2].GetMeetingLink()?.AbsoluteUri == explicitLocation.AssignedLocation &&
    explicitLocation.BodyReads == 0 && explicitLocation.PropertyAccessorReads == 0,
    "A valid location link must take precedence without reading descriptions.");
Assert(visibleInvites[3].Location == missingDescription.AssignedLocation && visibleInvites[3].GetMeetingLink() is null,
    "An unavailable description changed the location or supplied a link.");

var canceledByOrganizer = F(range.Start.AddHours(2), range.Start.AddHours(3));
canceledByOrganizer.AssignedMeetingStatus = 5;
canceledByOrganizer.AssignedLocation = ConferenceUrl;
canceledByOrganizer.AssignedRequiredAttendees = "Организатор";
var retainedAfterCancellation = F(range.Start.AddHours(3), range.Start.AddHours(4));
retainedAfterCancellation.AssignedMeetingStatus = 7;
retainedAfterCancellation.AssignedBody = InviteBody;
retainedAfterCancellation.AssignedPropertyAccessor = htmlAccessor;
retainedAfterCancellation.AssignedOptionalAttendees = "Участник";
var unreadableStatus = F(range.Start.AddHours(4), range.Start.AddHours(5));
unreadableStatus.MeetingStatusError = ObjectNotFound;
var confirmedMeeting = F(range.Start.AddHours(5), range.Start.AddHours(6));
confirmedMeeting.AssignedMeetingStatus = 3;
var firstCanceled = appointments.Count;
var cancellationSkips = (int)Call(visit, new FakeSession(new FakeCollection([
    canceledByOrganizer, retainedAfterCancellation, unreadableStatus, confirmedMeeting])), range.Start, range.End, visitor)!;
var cancellationRead = appointments.Skip(firstCanceled).ToArray();
Assert(cancellationSkips == 1 && cancellationRead.Length == 3 && !cancellationRead[2].IsCanceled,
    "An unreadable status should make the read partial, while a received meeting remains active.");
foreach (var canceled in cancellationRead.Take(2))
{
    Assert(canceled.IsCanceled && canceled.Subject == "Встреча отменена" && canceled.GetMeetingLink() is null &&
        canceled.Location.Length == 0 && canceled.ConferenceUrl.Length == 0 && canceled.Attendees.Count == 0 &&
        canceled.CategoryColor is null && canceled.EntryId.Length > 0 && canceled.GlobalId.Length > 0,
        "Canceled meetings must retain their occurrence identity without exposing invitation details.");
    Assert(JsonSerializer.Deserialize<CalendarAppointment>(JsonSerializer.Serialize(canceled))?.IsCanceled == true,
        "A confirmed cancellation must survive the worker JSON round trip.");
}
foreach (var canceled in new[] { canceledByOrganizer, retainedAfterCancellation })
{
    Assert(canceled.SubjectReads == 0 && canceled.LocationReads == 0 && canceled.BodyReads == 0 &&
        canceled.PropertyAccessorReads == 0 && canceled.RequiredAttendeesReads == 0 && canceled.OptionalAttendeesReads == 0 &&
        canceled.CategoriesReads == 0, "The provider read invitation details for a canceled meeting.");
}

var unconfigured = F(range.Start.AddHours(6), range.Start.AddHours(7));
unconfigured.AssignedLocation = "ВКС";
unconfigured.AssignedBody = InviteBody;
unconfigured.AssignedPropertyAccessor = htmlAccessor;
conferenceDomains = Array.Empty<string>();
Call(visit, new FakeSession(new FakeCollection([unconfigured])), range.Start, range.End, visitor);
conferenceDomains = allowedConferenceDomains;
Assert(appointments[^1].GetMeetingLink() is null && unconfigured.BodyReads == 0 && unconfigured.PropertyAccessorReads == 0,
    "An empty conference domain list must skip reading descriptions.");

const string TrueConfHost = "trueconf.meetings.example";
const string TrueConfTextUrl = "HTTPS://trueconf.meetings.example:443/c/test%20plain?key=a%2Bb&mode=web#join";
const string TrueConfHtmlUrl = "https://trueconf.meetings.example:443/c/test%2Fhtml?key=c%2Bd&mode=web#lobby";
var trueConfText = F(range.Start.AddHours(2), range.Start.AddHours(3));
trueConfText.AssignedLocation = "";
trueConfText.AssignedBody = $"Для доступа через браузер перейдите по ссылке:\r\n{TrueConfTextUrl}";
var trueConfHtml = F(range.Start.AddHours(3), range.Start.AddHours(4));
trueConfHtml.AssignedLocation = "Переговорная";
trueConfHtml.AssignedBody = "Материалы встречи https://docs.example/outline";
string trueConfHtmlHref = TrueConfHtmlUrl.Replace("&", "&amp;", StringComparison.Ordinal);
var trueConfHtmlAccessor = new FakePropertyAccessor(Encoding.UTF8.GetBytes(
    $"<p>Для доступа через браузер перейдите по ссылке: <a href='{trueConfHtmlHref}'>Подключиться</a></p>"));
trueConfHtml.AssignedPropertyAccessor = trueConfHtmlAccessor;
var trueConfSession = new FakeSession(new FakeCollection([trueConfText, trueConfHtml]));
conferenceDomains = ConferenceDomains.CreateDefaults().Append(TrueConfHost).ToArray();
var firstTrueConf = appointments.Count;
var trueConfSkips = (int)Call(visit, trueConfSession, range.Start, range.End, visitor)!;
Assert(trueConfSkips == 0 && appointments.Count == firstTrueConf + 2, "Both TrueConf invitations must be read.");
var textMeeting = appointments[firstTrueConf];
Assert(textMeeting.Location == "" && textMeeting.ConferenceUrl == TrueConfTextUrl &&
    textMeeting.GetMeetingLink()?.OriginalString == TrueConfTextUrl && trueConfText.BodyReads == 1 &&
    trueConfText.PropertyAccessorReads == 0,
    "A plain-text TrueConf invitation with an empty location must preserve its original join URL.");
var htmlMeeting = appointments[firstTrueConf + 1];
Assert(htmlMeeting.Location == trueConfHtml.AssignedLocation && htmlMeeting.ConferenceUrl == TrueConfHtmlUrl &&
    htmlMeeting.GetMeetingLink()?.OriginalString == TrueConfHtmlUrl && trueConfHtmlAccessor.Reads == 1,
    "A TrueConf HTML invitation must preserve the decoded href when the location has no URL.");

conferenceDomains = conferenceDomains.Where(domain => !domain.Equals(TrueConfHost, StringComparison.OrdinalIgnoreCase))
    .ToArray();
var firstWithoutTrueConf = appointments.Count;
var skipsWithoutTrueConf = (int)Call(visit, trueConfSession, range.Start, range.End, visitor)!;
conferenceDomains = allowedConferenceDomains;
Assert(skipsWithoutTrueConf == 0 && appointments.Count == firstWithoutTrueConf + 2 &&
    appointments.Skip(firstWithoutTrueConf).All(appointment => appointment.GetMeetingLink() is null),
    "Removing the TrueConf host disables description links for both invitation formats.");

foreach (int code in new[] { unchecked((int)0x80010001), unchecked((int)0x80010108), unchecked((int)0x80040200) })
{
    var failure = F(range.Start, range.Start.AddMinutes(30));
    failure.EntryError = code;
    try
    {
        Call(visit, new FakeSession(new FakeCollection([failure, normal])), range.Start, range.End, visitor);
        throw new InvalidOperationException($"Systemic COM HRESULT {code:X8} was swallowed.");
    }
    catch (COMException error) when (error.HResult == code) { passed++; }

    var categoryFailure = F(range.Start, range.Start.AddMinutes(30));
    categoryFailure.CategoriesError = code;
    try
    {
        Call(visit, new FakeSession(new FakeCollection([categoryFailure, normal])), range.Start, range.End, visitor);
        throw new InvalidOperationException($"Systemic COM HRESULT {code:X8} from Categories was swallowed.");
    }
    catch (COMException error) when (error.HResult == code) { passed++; }

    var statusFailure = F(range.Start, range.Start.AddMinutes(30));
    statusFailure.MeetingStatusError = code;
    try
    {
        Call(visit, new FakeSession(new FakeCollection([statusFailure, normal])), range.Start, range.End, visitor);
        throw new InvalidOperationException($"Systemic COM HRESULT {code:X8} from MeetingStatus was swallowed.");
    }
    catch (COMException error) when (error.HResult == code) { passed++; }
}

var collection = new FakeCollection([normal]) { NextError = unchecked((int)0x8004010F) };
try
{
    Call(visit, new FakeSession(collection), range.Start, range.End, visitor);
    throw new InvalidOperationException("Collection error was swallowed.");
}
catch (COMException error) when (error.HResult == collection.NextError) { passed++; }

var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
var firstFoldStart = new DateTime(2026, 11, 1, 5, 30, 0, DateTimeKind.Utc);
var secondFoldStart = firstFoldStart.AddHours(1);
var earlierFold = F(firstFoldStart, firstFoldStart.AddMinutes(15));
var laterFold = F(secondFoldStart, secondFoldStart.AddMinutes(15));
Assert(TimeZoneInfo.ConvertTimeFromUtc(earlierFold.StartUTC, newYork) == TimeZoneInfo.ConvertTimeFromUtc(laterFold.StartUTC, newYork),
    "The two occurrences must share their New York wall-clock start during the repeated hour.");
var recurringSession = new FakeSession(new FakeCollection([earlierFold, laterFold]));
var foldLocal = AgendaLayout.DayBoundsUtc(laterFold.StartUTC.ToLocalTime());
Call(visit, recurringSession, foldLocal.Start, foldLocal.End, visitor);
Call(open, recurringSession, appointments.Last(item => item.StartUtc == secondFoldStart));
Assert(!earlierFold.Displayed && laterFold.Displayed, "Recurring calendar lookup chose wrong occurrence during fall-back.");

var unreadableBeforeTarget = F(range.Start.AddHours(1), range.Start.AddHours(1.25));
unreadableBeforeTarget.StartError = ObjectNotFound;
var validOccurrence = F(range.Start.AddHours(3), range.Start.AddHours(3.25));
var sessionWithBadNeighbor = new FakeSession(new FakeCollection([unreadableBeforeTarget, validOccurrence]));
appointments.Clear();
var badNeighborCount = (int)Call(visit, sessionWithBadNeighbor, range.Start, range.End, visitor)!;
Assert(badNeighborCount == 1 && appointments.Count == 1 && appointments[0].StartUtc == validOccurrence.StartUTC,
    "The calendar must read one valid recurring target and skip the malformed item.");
var selected = appointments.Single();
Call(open, sessionWithBadNeighbor, selected);
Assert(validOccurrence.Displayed, "An unrelated malformed item prevented a visible recurring occurrence from opening.");

var brokenIdentity = F(selected.StartUtc, selected.EndUtc);
brokenIdentity.EntryError = ObjectNotFound;
brokenIdentity.AssignedGlobalId = "other-series";
var alternativeId = F(selected.StartUtc, selected.EndUtc);
alternativeId.EntryError = ObjectNotFound;
Call(open, new FakeSession(new FakeCollection([brokenIdentity, alternativeId])), selected);
Assert(!brokenIdentity.Displayed && alternativeId.Displayed,
    "Opening must skip invalid unrelated IDs and accept the selected occurrence's readable GlobalAppointmentID.");

var lastResort = F(selected.StartUtc, selected.EndUtc);
var displayFailure = F(selected.StartUtc, selected.EndUtc);
displayFailure.DisplayError = ObjectNotFound;
try
{
    Call(open, new FakeSession(new FakeCollection([displayFailure, lastResort])), selected);
    throw new InvalidOperationException("Opening must report the selected occurrence's Display error.");
}
catch (InvalidOperationException error) when (error.InnerException is COMException { HResult: ObjectNotFound })
{
    Assert(error.Message.Contains("открыть выбранную встречу", StringComparison.Ordinal) &&
        displayFailure.DisplayCalls == 1 && lastResort.DisplayCalls == 0,
        "The selected occurrence's open error must stay distinct from a missing occurrence.");
}

var directMaster = F(range.Start.AddYears(-1), range.Start.AddYears(-1).AddHours(1));
directMaster.RecurrenceState = 1;
var directSeries = new FakeSession(new FakeCollection([])) { EntryLookup = directMaster };
Call(openSeries, directSeries, selected);
Assert(directMaster.Displayed && directSeries.TableRequests == 0,
    "Opening a series must display the master returned by EntryID without searching the folder.");

const string goidSignature = "040000008200E00074C5B7101A82E008";
const string goidSuffix = "1122334455667788000000000000000000000000";
var exception = F(selected.StartUtc, selected.EndUtc);
exception.RecurrenceState = 3;
var oldMaster = F(range.Start.AddYears(-2), range.Start.AddYears(-2).AddHours(1));
oldMaster.RecurrenceState = 1;
oldMaster.AssignedGlobalId = goidSignature + "00000000" + goidSuffix;
var unrelatedMaster = F(range.Start, range.Start.AddHours(1));
unrelatedMaster.RecurrenceState = 1;
var unexpanded = new FakeCollection([.. Enumerable.Repeat(unrelatedMaster, 25_001), oldMaster]) { IncludeRecurrences = true };
var modifiedOccurrence = selected with { GlobalId = goidSignature + "07EA0B01" + goidSuffix };
var seriesSession = new FakeSession(unexpanded) { EntryLookup = exception };
Call(openSeries, seriesSession, modifiedOccurrence);
Assert(oldMaster.Displayed && !exception.Displayed && !unrelatedMaster.Displayed && !unexpanded.IncludeRecurrences &&
    seriesSession.TableRequests == 1,
    "An unsupported table must fall back to the unexpanded calendar, including a master after the former 25,000-item limit.");

var cleanGlobalId = Convert.FromHexString(oldMaster.AssignedGlobalId);
var tableMaster = F(range.Start.AddYears(-3), range.Start.AddYears(-3).AddHours(1));
tableMaster.RecurrenceState = 1;
var unrelatedBytes = (byte[])cleanGlobalId.Clone();
unrelatedBytes[20] ^= 0x01;
var largeTable = new FakeTable([.. Enumerable.Repeat<(string?, byte[]?)>(("other-master", unrelatedBytes), 25_001),
    ("modified-occurrence", cleanGlobalId), ("table-master", cleanGlobalId)]);
var tableItems = new FakeCollection([]);
var tableSession = new FakeSession(tableItems)
{
    EntryLookup = exception,
    SeriesTable = largeTable,
    NamedEntries = new Dictionary<string, FakeAppointment> { ["table-master"] = tableMaster, ["modified-occurrence"] = exception }
};
Call(openSeries, tableSession, modifiedOccurrence);
Assert(tableMaster.Displayed && !exception.Displayed && tableItems.FirstReads == 0 && tableSession.TableRequests == 1 &&
    tableSession.EntryRequests == 3 && largeTable.BatchRequests is > 1 and < 110,
    "A large filtered table must batch compact rows, check the exact ID and display only a recurring master.");

var incompleteTableItems = new FakeCollection([oldMaster]);
var incompleteTableSession = new FakeSession(incompleteTableItems) { SeriesTable = new FakeTable([("table-master", null)]) };
var previousDisplays = oldMaster.DisplayCalls;
Call(openSeries, incompleteTableSession, modifiedOccurrence);
Assert(oldMaster.DisplayCalls == previousDisplays + 1 && incompleteTableItems.FirstReads == 1,
    "A table without a readable clean ID must fall back to the saved appointments.");

var missingTableItems = new FakeCollection([]);
var missingTableSession = new FakeSession(missingTableItems) { SeriesTable = new FakeTable([("other-master", unrelatedBytes)]) };
try
{
    Call(openSeries, missingTableSession, modifiedOccurrence);
    throw new Exception("A missing series was reported as opened.");
}
catch (InvalidOperationException error)
{
    Assert(error.Message.Contains("Ряд встреч перемещён или удалён", StringComparison.Ordinal) && missingTableItems.FirstReads == 0,
        "A complete table should report a missing series without enumerating all Outlook items.");
}

const int ServerBusy = unchecked((int)0x8001010A);
var busyTableItems = new FakeCollection([oldMaster]);
try
{
    Call(openSeries, new FakeSession(busyTableItems) { TableError = ServerBusy }, modifiedOccurrence);
    throw new Exception("A busy Outlook server was treated as a missing table.");
}
catch (COMException error) when (error.HResult == ServerBusy)
{
    Assert(busyTableItems.FirstReads == 0, "A busy Outlook server must surface the error without a long fallback scan.");
}

try
{
    Call(openSeries, seriesSession, selected with { IsRecurring = false });
    throw new Exception("A nonrecurring item was accepted as a series.");
}
catch (InvalidOperationException error)
{
    Assert(error.Message.Contains("нет повторяющегося ряда", StringComparison.Ordinal),
        "Expected a message for nonrecurring items.");
}

Console.WriteLine($"PASS: {passed} Outlook provider checks with a simulated COM calendar.");

public sealed class FakeSession(FakeCollection collection, FakeStore? store = null, FakeCategoryCollection? categories = null)
{
    public FakeAppointment? EntryLookup { get; init; }
    public FakeTable? SeriesTable { get; init; }
    public int? TableError { get; init; }
    public IReadOnlyDictionary<string, FakeAppointment> NamedEntries { get; init; } = new Dictionary<string, FakeAppointment>();
    public int CategoryReads { get; private set; }
    public int StoreReads { get; private set; }
    public int EntryRequests { get; private set; }
    public int TableRequests { get; private set; }
    public FakeCategoryCollection? Categories { get { CategoryReads++; return categories; } }
    public FakeAppointment? GetItemFromID(string entryId, string storeId)
    {
        EntryRequests++;
        return storeId == "store-id" ? (entryId == "shared-series-id" ? EntryLookup : NamedEntries.GetValueOrDefault(entryId)) : null;
    }

    public FakeFolder GetDefaultFolder(int folder)
    {
        if (folder != 9) throw new InvalidOperationException("Unexpected folder.");
        return new FakeFolder(collection, () => { StoreReads++; return store; }, () =>
        {
            TableRequests++;
            return TableError is null && SeriesTable is not null ? SeriesTable :
                throw new COMException("Table unavailable", TableError ?? unchecked((int)0x80040102));
        });
    }
}

public sealed class FakeFolder(FakeCollection items, Func<FakeStore?> store, Func<FakeTable> table)
{
    public string StoreID => "store-id";
    public FakeCollection Items => items;
    public FakeStore? Store => store();

    public FakeTable GetTable(string filter)
    {
        if (filter != "@SQL=\"http://schemas.microsoft.com/mapi/id/{00062002-0000-0000-C000-000000000046}/8223000B\" = 1")
            throw new InvalidOperationException("The table must filter on the recurring-series boolean property.");
        return table();
    }
}

public sealed class FakeTable((string?, byte[]?)[] rows)
{
    private int index;
    public FakeTableColumns Columns { get; } = new();
    public bool EndOfTable => index >= rows.Length;
    public int BatchRequests { get; private set; }

    public object?[,] GetArray(int maxRows)
    {
        if (!Columns.Names.SequenceEqual(["EntryID", "http://schemas.microsoft.com/mapi/id/{6ED8DA90-450B-101B-98DA-00AA003F1305}/00230102"]))
            throw new InvalidOperationException("The search should fetch only EntryID and the binary clean global identifier.");
        if (maxRows <= 0 || maxRows > 1_024)
            throw new InvalidOperationException("The table must be read in bounded-size batches.");

        BatchRequests++;
        var count = Math.Min(maxRows, rows.Length - index);
        var result = new object?[2, count];
        for (var row = 0; row < count; row++)
        {
            var (entryId, globalId) = rows[index++];
            result[0, row] = entryId;
            result[1, row] = globalId;
        }
        return result;
    }
}

public sealed class FakeTableColumns
{
    public List<string> Names { get; } = ["DefaultColumn"];
    public void RemoveAll() => Names.Clear();
    public object Add(string name)
    {
        Names.Add(name);
        return name;
    }
}

public sealed class FakeStore(FakeCategoryCollection? categories)
{
    public FakeCategoryCollection? Categories => categories;
}

public sealed class FakeCategoryCollection(FakeCategory[] categories)
{
    public int CountReads { get; private set; }
    public int Count { get { CountReads++; return categories.Length; } }
    public FakeCategory Item(int index) => categories[index - 1];
}

public sealed class FakeCategory(string name, int color, uint border, uint gradient = 0)
{
    public string Name => name;
    public int Color => color;
    public int? BorderError { get; init; }
    public uint CategoryBorderColor => BorderError is int code ? throw new COMException("border problem", code) : border;
    public uint CategoryGradientTopColor => gradient;
}

public sealed class FakeCollection(FakeAppointment[] appointments)
{
    private int index;
    private bool sorted;
    public bool IncludeRecurrences { get; set; }
    public int? NextError { get; init; }
    public int FirstReads { get; private set; }
    public void Sort(string property, bool descending) => sorted = property == "[Start]" && !descending;
    public FakeCollection Restrict(string filter)
    {
        if (!sorted || !IncludeRecurrences || !filter.Contains("[End] >=")) throw new InvalidOperationException("Filter contract changed.");
        return this;
    }
    public FakeAppointment? GetFirst()
    {
        FirstReads++;
        return appointments.Length > 0 ? appointments[index = 0] : null;
    }
    public FakeAppointment? GetNext()
    {
        if (NextError is int code) throw new COMException("collection error", code);
        return ++index < appointments.Length ? appointments[index] : null;
    }
}

public sealed class FakeAppointment(DateTime start, DateTime end, bool isPrivate)
{
    public int StartReads { get; private set; }
    public int EndReads { get; private set; }
    public int SubjectReads { get; private set; }
    public int LocationReads { get; private set; }
    public int BodyReads { get; private set; }
    public int PropertyAccessorReads { get; private set; }
    public int CategoriesReads { get; private set; }
    public int RequiredAttendeesReads { get; private set; }
    public int OptionalAttendeesReads { get; private set; }
    public bool Displayed { get; private set; }
    public int DisplayCalls { get; private set; }
    public int? DisplayError { get; set; }
    public string AssignedGlobalId { get; set; } = "shared-global-id";
    public int? EntryError { get; set; }
    public int AssignedMeetingStatus { get; set; } = 1;
    public int? MeetingStatusError { get; set; }
    public int? CategoriesError { get; set; }
    public string AssignedLocation { get; set; } = "Sensitive address";
    public string? AssignedBody { get; set; }
    public int? BodyError { get; set; }
    public FakePropertyAccessor? AssignedPropertyAccessor { get; set; }
    public string? AssignedCategories { get; set; }
    public string? AssignedRequiredAttendees { get; set; }
    public string? AssignedOptionalAttendees { get; set; }
    public int? RequiredAttendeesError { get; set; }
    public int? OptionalAttendeesError { get; set; }
    public int? StartError { get; set; }
    public DateTime StartUTC { get { StartReads++; return StartError is int code ? throw new COMException("item start problem", code) : start; } }
    public DateTime EndUTC { get { EndReads++; return end; } }
    public int MeetingStatus => MeetingStatusError is int code ? throw new COMException("meeting status problem", code) : AssignedMeetingStatus;
    public string Subject { get { SubjectReads++; return "Sensitive topic"; } }
    public string Location { get { LocationReads++; return AssignedLocation; } }
    public string? Body
    {
        get
        {
            BodyReads++;
            return BodyError is int code ? throw new COMException("description problem", code) : AssignedBody;
        }
    }
    public FakePropertyAccessor? PropertyAccessor { get { PropertyAccessorReads++; return AssignedPropertyAccessor; } }
    public string? Categories
    {
        get
        {
            CategoriesReads++;
            return CategoriesError is int code ? throw new COMException("categories problem", code) : AssignedCategories;
        }
    }
    public string? RequiredAttendees
    {
        get
        {
            RequiredAttendeesReads++;
            return RequiredAttendeesError is int code ? throw new COMException("required attendees problem", code) : AssignedRequiredAttendees;
        }
    }
    public string? OptionalAttendees
    {
        get
        {
            OptionalAttendeesReads++;
            return OptionalAttendeesError is int code ? throw new COMException("optional attendees problem", code) : AssignedOptionalAttendees;
        }
    }
    public string EntryID => EntryError is int code ? throw new COMException("item property problem", code) : "shared-series-id";
    public int Class => 26;
    public int Sensitivity => isPrivate ? 2 : 0;
    public bool IsRecurring => true;
    public int RecurrenceState { get; set; } = 2;
    public bool AllDayEvent => false;
    public string GlobalAppointmentID => AssignedGlobalId;
    public void Display(bool modal)
    {
        DisplayCalls++;
        if (DisplayError is int code)
            throw new COMException("display error", code);
        Displayed = !modal;
    }
}

public sealed class FakePropertyAccessor(byte[] html)
{
    public int Reads { get; private set; }

    public byte[] GetProperty(string name)
    {
        if (name != "http://schemas.microsoft.com/mapi/proptag/0x10130102")
            throw new InvalidOperationException("The conference fallback requested an unexpected MAPI property.");
        Reads++;
        return html;
    }
}

