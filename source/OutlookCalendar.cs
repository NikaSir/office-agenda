using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Mail;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Win32;

namespace OutlookAgenda;

public sealed class OutlookCalendar : IDisposable
{
    private const int CalendarFolder = 9;
    private const int AppointmentClass = 26;
    private const int RecurrenceMaster = 1;
    private const int PrivateSensitivity = 2;
    private const int MeetingCanceled = 5;
    private const int MeetingReceivedAndCanceled = 7;
    private const int CalendarItemLimit = 25_000;
    private const int SeriesTableBatchSize = 256;
    private const string MapiPropertyTag = "http://schemas.microsoft.com/mapi/proptag/";
    private const string HtmlBodyProperty = MapiPropertyTag + "0x10130102";
    private const string InternetCodePageProperty = MapiPropertyTag + "0x3FDE0003";
    private const string MapiNamedProperty = "http://schemas.microsoft.com/mapi/id/";
    private const string CleanGlobalObjectIdColumn = MapiNamedProperty + "{6ED8DA90-450B-101B-98DA-00AA003F1305}/00230102";
    private const string SeriesTableFilter = "@SQL=\"" + MapiNamedProperty + "{00062002-0000-0000-C000-000000000046}/8223000B\" = 1";
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private const int OutlookObjectUnavailable = unchecked((int)0x80080005);
    private const int OutlookInvalidObject = unchecked((int)0x80040108);
    private const int OutlookObjectDeleted = unchecked((int)0x8004010A);
    private const int OutlookBusy = unchecked((int)0x8004010B);
    private const int OutlookObjectNotFound = unchecked((int)0x8004010F);
    private const int OutlookCorruptData = unchecked((int)0x8004011B);
    private const int CallRejected = unchecked((int)0x80010001);
    private const int ServerBusy = unchecked((int)0x8001010A);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly TaskCompletionSource<Dispatcher> dispatcherReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool disposed;

    public OutlookCalendar()
    {
        var thread = new Thread(() =>
        {
            dispatcherReady.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Outlook calendar"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public Task<CalendarReadResult> ReadAsync(DateTime start, DateTime end, IReadOnlyList<string> conferenceDomains)
    {
        ArgumentNullException.ThrowIfNull(conferenceDomains);
        var startUtc = UtcRangeBoundary(start);
        var endUtc = UtcRangeBoundary(end);
        if (endUtc <= startUtc)
            throw new ArgumentOutOfRangeException(nameof(end));

        return OnOutlookThreadAsync(session =>
        {
            var appointments = new List<CalendarAppointment>();
            var skippedItems = VisitCalendar(session, startUtc, endUtc, (item, storeId, itemStartUtc, itemEndUtc, categories) =>
            {
                appointments.Add(ReadAppointment(item, storeId, itemStartUtc, itemEndUtc, categories, conferenceDomains));
                return true;
            });
            return new CalendarReadResult(appointments, skippedItems);
        });
    }

    public Task OpenAsync(CalendarAppointment appointment, bool openSeries = false)
    {
        ArgumentNullException.ThrowIfNull(appointment);
        return OnOutlookThreadAsync(session =>
        {
            if (openSeries)
                OpenRecurringSeries(session, appointment);
            else
                OpenAppointment(session, appointment);
            return true;
        });
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        _ = dispatcherReady.Task.ContinueWith(
            task => task.Result.BeginInvokeShutdown(DispatcherPriority.Send),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task<T> OnOutlookThreadAsync<T>(Func<object, T> action)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var dispatcher = await dispatcherReady.Task.ConfigureAwait(false);
        return await dispatcher.InvokeAsync(() => WithOutlook(action)).Task.ConfigureAwait(false);
    }

    private static T WithOutlook<T>(Func<object, T> action)
    {
        using var access = OutlookAccess.Enter("calendar", OutlookAccess.CalendarWaitMilliseconds);
        object? application = null;
        object? session = null;
        Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, 2)); // COINIT_APARTMENTTHREADED

        try
        {
            var outlookType = Type.GetTypeFromProgID("Outlook.Application");
            if (outlookType is null)
                throw new InvalidOperationException("Для календаря требуется установленный классический Outlook.");

            application = ConnectRunning(outlookType.GUID);
            if (application is null)
                throw new InvalidOperationException("Откройте классический Outlook и дождитесь его готовности.");

            session = ((dynamic)application).GetNamespace("MAPI");
            if (session is null)
                throw new InvalidOperationException("Откройте классический Outlook и настройте почтовый профиль.");

            return action(session);
        }
        catch (COMException error) when (error.HResult == ClassNotRegistered)
        {
            throw new InvalidOperationException("Для календаря требуется установленный классический Outlook.", error);
        }
        catch (COMException error) when (error.HResult == OutlookObjectUnavailable)
        {
            throw new InvalidOperationException("Запустите классический Outlook и повторите попытку.", error);
        }
        catch (COMException error) when (error.HResult is CallRejected or ServerBusy or OutlookBusy)
        {
            throw new InvalidOperationException("Outlook занят. Закройте его диалоговое окно, если оно открыто, и повторите попытку.", error);
        }
        catch (COMException error)
        {
            OutlookAccess.Log("calendar HRESULT 0x"+unchecked((uint)error.HResult).ToString("X8"));
            throw new InvalidOperationException("Не удалось получить доступ к календарю. Проверьте почтовый профиль классического Outlook.", error);
        }
        finally
        {
            try { try { Release(session); } finally { Release(application); } } finally { CoUninitialize(); }
        }
    }

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CoUninitialize();

    // .NET 10 does not expose Marshal.GetActiveObject; use the ROT without activating Outlook.
    [DllImport("oleaut32.dll", PreserveSig = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetActiveObject(ref Guid clsid, IntPtr reserved,
        [MarshalAs(UnmanagedType.IUnknown)] out object? application);

    internal static object? ConnectRunning(Guid clsid)
    {
        int hr = GetActiveObject(ref clsid, IntPtr.Zero, out object? result);
        if (hr == unchecked((int)0x800401E3)) return null; // MK_E_UNAVAILABLE
        Marshal.ThrowExceptionForHR(hr);
        return result;
    }

    private static int VisitCalendar(
        object session, DateTime startUtc, DateTime endUtc,
        Func<object, string, DateTime, DateTime, AppointmentCategoryColors, bool> visitor)
    {
        object? folder = null;
        object? items = null;
        object? matches = null;
        var skippedItems = 0;

        try
        {
            folder = ((dynamic)session).GetDefaultFolder(CalendarFolder);
            var storeId = (string)((dynamic)folder!).StoreID;
            var categoryColors = new AppointmentCategoryColors(session, folder!);
            items = ((dynamic)folder!).Items;
            dynamic calendar = items!;

            // Outlook expands recurring items only when sorted by ascending Start before Restrict.
            calendar.Sort("[Start]", false);
            calendar.IncludeRecurrences = true;
            // Jet compares local wall times. Include the whole boundary day if the range
            // ends after its first instant, then compare actual instants in UTC below.
            var filterStart = startUtc.ToLocalTime().Date;
            var localEnd = endUtc.ToLocalTime();
            var filterEnd = localEnd.Date;
            if (endUtc != AgendaLayout.DayBoundsUtc(localEnd).Start)
                filterEnd = filterEnd.AddDays(1);
            matches = calendar.Restrict($"[Start] < '{FormatFilterDate(filterEnd)}' AND [End] >= '{FormatFilterDate(filterStart)}'");
            dynamic results = matches!;
            var visited = 0;

            for (object? item = results.GetFirst(); item is not null; item = results.GetNext())
            {
                try
                {
                    // Count is undefined for collections that expand recurrence.
                    if (++visited > CalendarItemLimit)
                        throw new InvalidOperationException("Outlook вернул слишком много встреч за запрошенный период.");

                    dynamic candidate = item;
                    if ((int)candidate.Class != AppointmentClass)
                        continue;

                    var itemStartUtc = DateTime.SpecifyKind((DateTime)candidate.StartUTC, DateTimeKind.Utc);
                    var itemEndUtc = DateTime.SpecifyKind((DateTime)candidate.EndUTC, DateTimeKind.Utc);
                    if (itemEndUtc < itemStartUtc)
                    {
                        skippedItems++;
                        continue;
                    }

                    var overlaps = itemStartUtc < endUtc && (itemEndUtc > startUtc || itemStartUtc == startUtc);
                    if (overlaps && !visitor(item, storeId, itemStartUtc, itemEndUtc, categoryColors))
                        break;
                }
                catch (Exception error) when (IsUnreadableItem(error))
                {
                    skippedItems++;
                }
                finally
                {
                    Release(item);
                }
            }

            return skippedItems;
        }
        finally
        {
            Release(matches);
            Release(items);
            Release(folder);
        }
    }

    private static CalendarAppointment ReadAppointment(
        object item, string storeId, DateTime startUtc, DateTime endUtc, AppointmentCategoryColors categoryColors,
        IReadOnlyList<string> conferenceDomains)
    {
        dynamic appointment = item;
        var entryId = (string?)appointment.EntryID ?? string.Empty;
        var isCanceled = (int)appointment.MeetingStatus is MeetingCanceled or MeetingReceivedAndCanceled;
        var isPrivate = (int)appointment.Sensitivity == PrivateSensitivity;
        var showDetails = !isCanceled && !isPrivate;
        var subject = isCanceled ? "Встреча отменена"
            : isPrivate ? "Частная встреча" : ((string?)appointment.Subject)?.Trim();
        var location = showDetails ? ((string?)appointment.Location)?.Trim() ?? string.Empty : string.Empty;
        var recurring = (bool)appointment.IsRecurring;
        return new CalendarAppointment(
            entryId,
            storeId,
            string.IsNullOrEmpty(subject) ? "Без названия" : subject,
            location,
            startUtc.ToLocalTime(),
            endUtc.ToLocalTime(),
            (bool)appointment.AllDayEvent,
            isPrivate)
        {
            StartUtc = startUtc,
            EndUtc = endUtc,
            IsCanceled = isCanceled,
            CategoryColor = showDetails ? categoryColors.Resolve(item) : null,
            Attendees = showDetails ? ReadAttendees(item) : [],
            ConferenceUrl = showDetails && conferenceDomains.Count > 0 && CalendarAppointment.ParseLocationLink(location) is null
                ? ReadConferenceUrl(item, conferenceDomains)
                : string.Empty,
            IsRecurring = recurring,
            GlobalId = recurring || entryId.Length == 0
                ? (string?)appointment.GlobalAppointmentID ?? string.Empty
                : string.Empty
        };
    }

    private static IReadOnlyList<string> ReadAttendees(object item)
    {
        var requiredNames = ReadAttendeeDisplayNames(item, required: true);
        var optionalNames = ReadAttendeeDisplayNames(item, required: false);
        if (string.IsNullOrWhiteSpace(requiredNames) && string.IsNullOrWhiteSpace(optionalNames))
            return [];

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddNames(requiredNames);
        AddNames(optionalNames);
        return names;

        void AddNames(string? displayNames)
        {
            if (string.IsNullOrEmpty(displayNames))
                return;

            foreach (var entry in displayNames.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var name = MailAddress.TryCreate(entry, out var address) ? address.DisplayName : entry;
                name = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (name.Length == 0 || name.Any(char.IsControl))
                    continue;

                if (seen.Add(name))
                    names.Add(name);
            }
        }
    }

    private static string? ReadAttendeeDisplayNames(object item, bool required)
    {
        try
        {
            dynamic appointment = item;
            return required ? (string?)appointment.RequiredAttendees : (string?)appointment.OptionalAttendees;
        }
        catch (Exception error) when (IsOptionalAppointmentFieldFailure(error))
        {
            return null;
        }
    }

    private static string ReadConferenceUrl(object item, IReadOnlyList<string> conferenceDomains)
    {
        string? body = null;
        try
        {
            body = (string?)((dynamic)item).Body;
        }
        catch (Exception error) when (IsOptionalAppointmentFieldFailure(error))
        {
            // Some providers expose only the MAPI HTML representation.
        }

        var link = MeetingBodyLink.Find(body, conferenceDomains)
            ?? MeetingBodyLink.Find(null, conferenceDomains, ReadMapiHtmlBody(item));
        return link?.OriginalString ?? string.Empty;
    }

    private static string? ReadMapiHtmlBody(object item)
    {
        object? accessor = null;
        try
        {
            accessor = ((dynamic)item).PropertyAccessor;
            if (accessor is null)
                return null;

            object? value = ((dynamic)accessor).GetProperty(HtmlBodyProperty);
            return value switch
            {
                string text => text,
                byte[] { Length: > 0 } bytes => DecodeMapiHtml(bytes, accessor),
                _ => null
            };
        }
        catch (Exception error) when (IsOptionalAppointmentFieldFailure(error))
        {
            return null;
        }
        finally
        {
            Release(accessor);
        }
    }

    private static string DecodeMapiHtml(byte[] bytes, object accessor)
    {
        using var buffer = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(buffer, StrictUtf8, detectEncodingFromByteOrderMarks: true);
        try
        {
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            // A legacy provider can store HTML in the message's internet code page.
            return (ReadInternetEncoding(accessor) ?? Encoding.Latin1).GetString(bytes);
        }
    }

    private static Encoding? ReadInternetEncoding(object accessor)
    {
        try
        {
            return ((dynamic)accessor).GetProperty(InternetCodePageProperty) is int codePage && codePage > 0
                ? CodePagesEncodingProvider.Instance.GetEncoding(codePage)
                : null;
        }
        catch (Exception error) when (IsOptionalAppointmentFieldFailure(error) || error is ArgumentException)
        {
            return null;
        }
    }

    private static bool IsOptionalAppointmentFieldFailure(Exception error) =>
        error is COMException or InvalidComObjectException || IsOptionalOutlookFailure(error);

    private static void OpenAppointment(object session, CalendarAppointment appointment)
    {
        if (!appointment.IsRecurring && appointment.EntryId.Length > 0)
        {
            object? item = null;
            try
            {
                item = ((dynamic)session).GetItemFromID(appointment.EntryId, appointment.StoreId);
            }
            catch (COMException error) when (error.HResult == OutlookObjectNotFound)
            {
                throw new InvalidOperationException("Встреча перемещена или удалена. Обновите расписание.", error);
            }

            try
            {
                if (item is null)
                    throw new InvalidOperationException("Встреча перемещена или удалена. Обновите расписание.");

                DisplayAppointment(item);
                return;
            }
            finally
            {
                Release(item);
            }
        }

        // A series can share an EntryID across instances. Re-read the local day and
        // compare UTC starts, which can differ even when the wall times are identical.
        var opened = false;
        var (startUtc, endUtc) = AgendaLayout.DayBoundsUtc(appointment.StartUtc.ToLocalTime());
        VisitCalendar(session, startUtc, endUtc, (item, storeId, itemStartUtc, _, _) =>
        {
            dynamic candidate = item;
            if (!SameId(storeId, appointment.StoreId) || itemStartUtc != appointment.StartUtc)
                return true;

            var sameAppointment = MatchesId(appointment.EntryId, () => (string?)candidate.EntryID)
                || MatchesId(appointment.GlobalId, () => (string?)candidate.GlobalAppointmentID);
            if (!sameAppointment)
                return true;

            DisplayAppointment(item);
            opened = true;
            return false;
        });

        if (!opened)
            throw new InvalidOperationException("Встреча перемещена или удалена. Обновите расписание.");
    }

    private static void OpenRecurringSeries(object session, CalendarAppointment appointment)
    {
        if (!appointment.IsRecurring)
            throw new InvalidOperationException("У встречи нет повторяющегося ряда.");

        if (appointment.EntryId.Length > 0 && appointment.StoreId.Length > 0 &&
            TryOpenMasterByEntryId(session, appointment.EntryId, appointment.StoreId))
            return;

        if (appointment.GlobalId.Length > 0 && TryOpenMasterByGlobalId(session, appointment))
            return;

        throw new InvalidOperationException("Ряд встреч перемещён или удалён. Обновите расписание.");
    }

    private static bool TryOpenMasterByEntryId(object session, string entryId, string storeId)
    {
        object? item = null;
        try
        {
            item = ((dynamic)session).GetItemFromID(entryId, storeId);
            if (item is null || !IsSeriesMaster(item))
                return false;

            DisplayAppointment(item);
            return true;
        }
        catch (Exception error) when (IsUnreadableItem(error))
        {
            // A modified occurrence can have its own ID, and a table row can become stale.
            return false;
        }
        finally
        {
            Release(item);
        }
    }

    private static bool TryOpenMasterByGlobalId(object session, CalendarAppointment appointment)
    {
        object? folder = null;
        try
        {
            folder = ((dynamic)session).GetDefaultFolder(CalendarFolder);
            if (folder is null || !SameId((string)((dynamic)folder).StoreID, appointment.StoreId))
                return false;

            var seriesId = SeriesGlobalId(appointment.GlobalId);
            return TryOpenMasterFromTable(session, folder, seriesId, appointment.StoreId) ??
                TryOpenMasterFromItems(folder, seriesId);
        }
        finally
        {
            Release(folder);
        }
    }

    // Null means the provider could not give us a conclusive table result.
    private static bool? TryOpenMasterFromTable(object session, object folder, string seriesId, string storeId)
    {
        if (!seriesId.StartsWith(CalendarAppointment.GlobalObjectIdSignature, StringComparison.OrdinalIgnoreCase))
            return null;

        object? table = null;
        object? columns = null;
        try
        {
            var expectedId = Convert.FromHexString(seriesId);
            // Outlook can filter on the recurring-series flag, while binary IDs are read as columns.
            table = ((dynamic)folder).GetTable(SeriesTableFilter);
            if (table is null)
                return null;

            dynamic series = table;
            columns = series.Columns;
            dynamic tableColumns = columns!;
            tableColumns.RemoveAll();
            Release(tableColumns.Add("EntryID"));
            Release(tableColumns.Add(CleanGlobalObjectIdColumn));

            var foundRows = false;
            var incomplete = false;
            while (!(bool)series.EndOfTable)
            {
                Array rows = (Array)series.GetArray(SeriesTableBatchSize);
                if (rows.Length == 0 || rows.Rank != 2 || rows.GetLength(0) != 2)
                    return null;

                // GetArray uses [column, row]. A built-in EntryID is text and a namespaced binary ID is a byte array.
                foundRows = true;
                for (var row = 0; row < rows.GetLength(1); row++)
                {
                    if (rows.GetValue(1, row) is not byte[] id)
                    {
                        incomplete = true;
                        continue;
                    }
                    if (!id.AsSpan().SequenceEqual(expectedId))
                        continue;

                    if (rows.GetValue(0, row) is string { Length: > 0 } entryId &&
                        TryOpenMasterByEntryId(session, entryId, storeId))
                        return true;

                    incomplete = true;
                }
            }
            return foundRows && !incomplete ? false : null;
        }
        catch (Exception error) when (error is FormatException || IsOptionalOutlookFailure(error))
        {
            return null;
        }
        finally
        {
            Release(columns);
            Release(table);
        }
    }

    private static bool TryOpenMasterFromItems(object folder, string seriesId)
    {
        object? items = null;
        try
        {
            items = ((dynamic)folder).Items;
            dynamic calendar = items!;
            // Older providers can omit named columns. The unexpanded collection contains only saved items.
            // The Outlook worker deadline bounds this compatibility path regardless of calendar size.
            calendar.IncludeRecurrences = false;
            for (object? item = calendar.GetFirst(); item is not null; item = calendar.GetNext())
            {
                try
                {
                    if (!IsSeriesMaster(item) ||
                        !MatchesId(seriesId, () => SeriesGlobalId((string?)((dynamic)item).GlobalAppointmentID ?? "")))
                        continue;

                    DisplayAppointment(item);
                    return true;
                }
                catch (Exception error) when (IsUnreadableItem(error))
                {
                    // Skip unavailable entries while looking for the master.
                }
                finally
                {
                    Release(item);
                }
            }
            return false;
        }
        finally
        {
            Release(items);
        }
    }

    private static bool IsSeriesMaster(object item) =>
        (int)((dynamic)item).Class == AppointmentClass && (int)((dynamic)item).RecurrenceState == RecurrenceMaster;

    private static string SeriesGlobalId(string id)
    {
        // MS-OXOCAL: the clean ID for the series omits the occurrence date in bytes 16–19.
        return id.Length >= 80 && id.StartsWith(CalendarAppointment.GlobalObjectIdSignature, StringComparison.OrdinalIgnoreCase)
            ? string.Concat(id.AsSpan(0, 32), "00000000", id.AsSpan(40))
            : id;
    }

    private static bool SameId(string? first, string second) =>
        second.Length > 0 && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesId(string expected, Func<string?> readId)
    {
        if (expected.Length == 0)
            return false;

        try
        {
            return string.Equals(readId(), expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (IsUnreadableItem(error))
        {
            return false;
        }
    }

    private static void DisplayAppointment(object item)
    {
        try
        {
            ((dynamic)item).Display(false);
        }
        catch (Exception error) when (error is RuntimeBinderException ||
            error is COMException com && com.HResult is not (CallRejected or ServerBusy or OutlookBusy))
        {
            // Report the selected occurrence's failure instead of skipping it as an unreadable item.
            throw new InvalidOperationException("Не удалось открыть выбранную встречу в Outlook. Обновите расписание и повторите попытку.", error);
        }
    }

    private static bool IsUnreadableItem(Exception error) => error switch
    {
        COMException com => com.HResult is OutlookInvalidObject or OutlookObjectDeleted
            or OutlookObjectNotFound or OutlookCorruptData,
        InvalidCastException or RuntimeBinderException => true,
        _ => false
    };

    private static bool IsOptionalOutlookFailure(Exception error) => error switch
    {
        COMException com => com.HResult is not (CallRejected or ServerBusy or OutlookBusy or OutlookObjectUnavailable
            or unchecked((int)0x80010007) or unchecked((int)0x80010012) // RPC server stopped.
            or unchecked((int)0x80010108) or unchecked((int)0x8001010B) // Disconnected or call rejected.
            or unchecked((int)0x800706BA) or unchecked((int)0x800706BE) // RPC server unavailable or call failed.
            or unchecked((int)0x80040111) or unchecked((int)0x80040112) // MAPI logon or session limit.
            or unchecked((int)0x80040115) or unchecked((int)0x80040200)), // MAPI network error or session closed.
        InvalidCastException or RuntimeBinderException or UnauthorizedAccessException or NotSupportedException => true,
        _ => false
    };

    private static DateTime UtcRangeBoundary(DateTime date) =>
        date.Kind != DateTimeKind.Utc && date.TimeOfDay == TimeSpan.Zero
            ? AgendaLayout.DayBoundsUtc(date).Start
            : AgendaLayout.ToUtc(date);

    private static string FormatFilterDate(DateTime date) =>
        date.ToString("g", CultureInfo.CurrentCulture).Replace("'", "''", StringComparison.Ordinal);

    private sealed class AppointmentCategoryColors(object session, object folder)
    {
        private IReadOnlyDictionary<string, uint>? colors;
        private string? separator;

        internal uint? Resolve(object appointment)
        {
            string? assigned;
            try
            {
                assigned = (string?)((dynamic)appointment).Categories;
            }
            catch (Exception error) when (IsOptionalOutlookFailure(error))
            {
                return null;
            }
            if (string.IsNullOrWhiteSpace(assigned))
                return null;

            colors ??= ReadColors();
            separator ??= ReadCategorySeparator();
            foreach (var name in assigned.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (colors.TryGetValue(name, out var color))
                    return color;
            }
            return null;
        }

        private IReadOnlyDictionary<string, uint> ReadColors()
        {
            object? store = null;
            try
            {
                store = ((dynamic)folder).Store;
                if (store is not null && ReadPalette(store) is { } storeColors)
                    return storeColors;
            }
            catch (Exception error) when (IsOptionalOutlookFailure(error))
            {
                // Some stores do not provide their own category list.
            }
            finally
            {
                Release(store);
            }

            return ReadPalette(session) ?? new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, uint>? ReadPalette(object owner)
        {
            object? collection = null;
            try
            {
                collection = ((dynamic)owner).Categories;
                if (collection is null)
                    return null;

                dynamic categories = collection;
                var count = (int)categories.Count;
                var palette = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
                for (var index = 1; index <= count; index++)
                {
                    object? category = null;
                    try
                    {
                        category = categories.Item(index);
                        if (category is not null && (int)((dynamic)category).Color != 0
                            && ((string?)((dynamic)category).Name)?.Trim() is { Length: > 0 } name
                            && ReadCategoryColor(category) is { } color)
                        {
                            palette.TryAdd(name, color);
                        }
                    }
                    catch (Exception error) when (IsOptionalOutlookFailure(error))
                    {
                        // Other category colors remain available.
                    }
                    finally
                    {
                        Release(category);
                    }
                }
                return palette;
            }
            catch (Exception error) when (IsOptionalOutlookFailure(error))
            {
                return null;
            }
            finally
            {
                Release(collection);
            }
        }

        private static uint? ReadCategoryColor(object category)
        {
            try
            {
                var border = (uint)((dynamic)category).CategoryBorderColor;
                if (ToRgb(border) is { } color)
                    return color;
            }
            catch (Exception error) when (IsOptionalOutlookFailure(error))
            {
                // An older provider can expose the swatch's fill only.
            }

            return ToRgb((uint)((dynamic)category).CategoryGradientTopColor);
        }

        private static uint? ToRgb(uint oleColor)
        {
            // Plain RGB OLE colors and COLORREF both encode red in the low byte.
            if ((oleColor & 0xFF000000u) != 0
                && (!OperatingSystem.IsWindows() || OleTranslateColor(oleColor, IntPtr.Zero, out oleColor) != 0))
            {
                return null;
            }

            return ((oleColor & 0x0000FFu) << 16) | (oleColor & 0x00FF00u) | ((oleColor & 0xFF0000u) >> 16);
        }

        private static string ReadCategorySeparator()
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    const string key = @"HKEY_CURRENT_USER\Control Panel\International";
                    if (Registry.GetValue(key, "sList", null) is string { Length: > 0 } value)
                        return value;
                }
                catch (Exception error) when (error is UnauthorizedAccessException or IOException or SecurityException)
                {
                    // Use the culture separator if the Windows user setting is inaccessible.
                }
            }

            return CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        }

        [DllImport("oleaut32.dll", ExactSpelling = true)]
        private static extern int OleTranslateColor(uint color, IntPtr palette, out uint colorRef);
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }
}



    // Shared same-user/session gate for synchronous Outlook calls and lifecycle transitions.
    internal sealed class OutlookAccess : System.IDisposable
    {
        internal const int CalendarWaitMilliseconds = 8000;
        internal const string BusyMessage = "Outlook занят другим приложением Office Tools. Повторите попытку.";
        internal static System.TimeSpan RefreshInterval(string? error) =>
            System.TimeSpan.FromSeconds(System.String.Equals(error,BusyMessage,System.StringComparison.Ordinal)?4:45);
        private readonly System.Threading.Mutex mutex;
        private readonly string operation;
        private bool held;
        private OutlookAccess(System.Threading.Mutex mutex, string operation) { this.mutex = mutex; this.operation = operation; held = true; }
        internal static OutlookAccess Enter(string operation, int timeoutMilliseconds)
        {
            System.Threading.Mutex mutex;
            using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
            {
                var sid = identity.User ?? throw new InvalidOperationException("Не удалось определить пользователя Windows.");
                mutex = new System.Threading.Mutex(false, @"Local\OfficeTools.OutlookAccess.v1." + sid.Value);
            }
            try
            {
                bool acquired;
                try { acquired = mutex.WaitOne(timeoutMilliseconds); }
                catch (System.Threading.AbandonedMutexException) { acquired = true; Log("abandoned previous operation"); }
                if (!acquired) { Log(operation + ": busy"); throw new System.TimeoutException(BusyMessage); }
                Log(operation + ": begin");
                return new OutlookAccess(mutex, operation);
            }
            catch { mutex.Dispose(); throw; }
        }
        internal static void Log(string message)
        {
            try
            {
                string dir = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Office Tools", "Logs");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, "Agenda-Outlook.log");
                // No subjects, addresses, folder names, paths from messages or COM exception text.
                if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length >= 262144)
                    System.IO.File.WriteAllText(file, "");
                System.IO.File.AppendAllText(file, System.DateTime.UtcNow.ToString("o") + " " + message + System.Environment.NewLine);
            }
            catch { /* Diagnostics cannot interrupt Outlook or the application. */ }
        }
        public void Dispose()
        {
            if (!held) return;
            held = false;
            try { Log(operation + ": end"); mutex.ReleaseMutex(); }
            finally { mutex.Dispose(); }
        }
    }
