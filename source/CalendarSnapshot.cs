using System.Globalization;

namespace OutlookAgenda;

internal readonly record struct CalendarRange(DateTime Start, int DayCount)
{
    public const int MaximumDays = 9;

    public DateTime End => Start.AddDays(DayCount);

    public bool Contains(DateTime date) => date >= Start && date < End;

    public bool Intersects(CalendarRange other) =>
        DayCount > 0 && other.DayCount > 0 && Start < other.End && other.Start < End;
}

internal sealed record CalendarDay(
    IReadOnlyList<CalendarAppointment> Appointments,
    DateTime LastReadAt,
    DateTime? LastCompleteReadAt,
    bool IsPartial);

internal sealed class CalendarSnapshot
{
    private readonly Dictionary<DateTime, CalendarDay> _days;
    private readonly CalendarRange _readRange;
    private readonly CalendarReadResult _read;
    private readonly DateTime _readAt;

    public CalendarSnapshot(CalendarRange range, CalendarReadResult read, DateTime readAt)
    {
        _readRange = range;
        _read = read;
        _readAt = readAt;
        _days = new Dictionary<DateTime, CalendarDay>(range.DayCount);
        var isPartial = read.SkippedItems > 0;
        var appointments = read.Appointments.Where(appointment => !appointment.IsCanceled).ToArray();
        for (var index = 0; index < range.DayCount; index++)
        {
            var date = range.Start.AddDays(index);
            _days.Add(date, new CalendarDay(AgendaLayout.ForDay(appointments, date),
                readAt, isPartial ? null : readAt, isPartial));
        }
    }

    private CalendarSnapshot(Dictionary<DateTime, CalendarDay> days, CalendarRange range,
        CalendarReadResult read, DateTime readAt)
    {
        _days = days;
        _readRange = range;
        _read = read;
        _readAt = readAt;
    }

    public CalendarDay? DayOn(DateTime date) => _days.GetValueOrDefault(date.Date);

    public IReadOnlyList<CalendarAppointment>? AppointmentsOn(DateTime date) => DayOn(date)?.Appointments;

    public CalendarAppointment? ResolveReminder(CalendarAppointment previous, DateTime nowUtc, TimeSpan maximumAge)
    {
        if (_readAt > nowUtc || nowUtc - _readAt > maximumAge)
            return previous;

        // Inspect the latest Outlook response, including cancellations and moves found in a partial read.
        // The merged day cache can still contain older entries from before the refresh.
        var current = _read.Appointments.FirstOrDefault(item => AgendaLayout.SameOccurrence(previous, item)) ??
            _read.Appointments.FirstOrDefault(item => IsSameDatedException(previous, item));
        if (current is not null)
            return current.IsCanceled ? null : current;

        var startUtc = AgendaLayout.DayBoundsUtc(_readRange.Start).Start;
        var endUtc = AgendaLayout.DayBoundsUtc(_readRange.End).Start;
        bool covered = AgendaLayout.Overlaps(AgendaLayout.StartUtc(previous), AgendaLayout.EndUtc(previous), startUtc, endUtc);
        return _read.SkippedItems == 0 && covered ? null : previous;
    }

    public bool HasDataIn(CalendarRange range) => _days.Keys.Any(range.Contains);

    public bool HasPartialDaysIn(CalendarRange range) =>
        _days.Any(day => range.Contains(day.Key) && day.Value.IsPartial);

    public DateTime? OldestCompleteReadIn(CalendarRange range)
    {
        DateTime? oldest = null;
        for (var index = 0; index < range.DayCount; index++)
        {
            if (DayOn(range.Start.AddDays(index))?.LastCompleteReadAt is not { } completeReadAt)
                return null;
            if (oldest is null || completeReadAt < oldest)
                oldest = completeReadAt;
        }
        return oldest;
    }

    public CalendarSnapshot RetainFrom(DateTime firstDate) => Merge(previous: null, firstDate);

    public CalendarSnapshot RestrictConferenceLinks(IReadOnlyList<string> domains)
    {
        var allowed = new HashSet<string>(domains, StringComparer.OrdinalIgnoreCase);
        return new CalendarSnapshot(_days.ToDictionary(pair => pair.Key, pair => pair.Value with
        {
            Appointments = pair.Value.Appointments.Select(Restrict).ToArray()
        }), _readRange, _read with { Appointments = _read.Appointments.Select(Restrict).ToArray() }, _readAt);

        CalendarAppointment Restrict(CalendarAppointment appointment) =>
            string.IsNullOrEmpty(appointment.ConferenceUrl) ||
            (ConferenceDomains.Normalize(appointment.ConferenceUrl) is { } host && allowed.Contains(host))
                ? appointment : appointment with { ConferenceUrl = string.Empty };
    }

    public CalendarSnapshot Merge(CalendarSnapshot? previous, DateTime firstDate)
    {
        var days = new Dictionary<DateTime, CalendarDay>();
        var privateAppointments = previous is null ? null : _days.Values
            .SelectMany(day => day.Appointments)
            .Where(appointment => appointment.IsPrivate)
            .Distinct()
            .SelectMany(appointment => new[] { (Id: appointment.EntryId, Appointment: appointment),
                (Id: appointment.GlobalId, Appointment: appointment) })
            .Where(match => match.Id.Length > 0)
            .ToLookup(match => match.Id, match => match.Appointment, StringComparer.OrdinalIgnoreCase);
        var cancellations = _read.Appointments.Where(appointment => appointment.IsCanceled).ToArray();
        for (var index = 0; index < CalendarRange.MaximumDays; index++)
        {
            var date = firstDate.Date.AddDays(index);
            var fresh = DayOn(date);
            var cached = previous?.DayOn(date);
            var day = fresh ?? cached;
            if (cached is not null && (fresh is null || (fresh.IsPartial && cached.LastCompleteReadAt.HasValue)))
            {
                // Outlook reports a skipped count for the whole range. We cannot tell which
                // day's missing entries are temporary, so keep that day's last full result.
                day = cached with
                {
                    Appointments = MaskNewlyPrivate(RemoveCanceled(cached.Appointments, cancellations), privateAppointments),
                    LastReadAt = fresh?.LastReadAt ?? cached.LastReadAt,
                    IsPartial = fresh?.IsPartial ?? cached.IsPartial
                };
            }
            if (day is not null)
            {
                days.Add(date, day);
            }
        }

        return new CalendarSnapshot(days, _readRange, _read, _readAt);
    }

    private static IReadOnlyList<CalendarAppointment> RemoveCanceled(IReadOnlyList<CalendarAppointment> appointments,
        IReadOnlyList<CalendarAppointment> cancellations) => cancellations.Count == 0 ? appointments : appointments
            .Where(item => !cancellations.Any(canceled => AgendaLayout.SameOccurrence(item, canceled) ||
                IsSameDatedException(item, canceled))).ToArray();

    private static IReadOnlyList<CalendarAppointment> MaskNewlyPrivate(IReadOnlyList<CalendarAppointment> appointments,
        ILookup<string, CalendarAppointment>? privateAppointments)
    {
        if (privateAppointments is not { Count: > 0 })
            return appointments;

        CalendarAppointment[]? masked = null;
        for (var index = 0; index < appointments.Count; index++)
        {
            var appointment = appointments[index];
            if (appointment.IsPrivate ||
                (!privateAppointments[appointment.EntryId].Any(Matches) && !privateAppointments[appointment.GlobalId].Any(Matches)))
                continue;

            masked ??= appointments.ToArray();
            masked[index] = appointment with
            {
                IsPrivate = true, Subject = "Частная встреча", Location = string.Empty, CategoryColor = null,
                ConferenceUrl = string.Empty, Attendees = []
            };

            bool Matches(CalendarAppointment current) => AgendaLayout.SameOccurrence(appointment, current) ||
                IsSameDatedException(appointment, current);
        }
        return masked ?? appointments;
    }

    internal static bool IsSameDatedException(CalendarAppointment cached, CalendarAppointment current)
    {
        // MS-OXOCAL: a dated Global Object ID identifies the original instance even after a move.
        var id = cached.GlobalId;
        if (!cached.IsRecurring || !current.IsRecurring || id.Length < 80 || id.Length % 2 != 0 ||
            !string.Equals(id, current.GlobalId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(cached.StoreId, current.StoreId, StringComparison.OrdinalIgnoreCase) ||
            !id.StartsWith(CalendarAppointment.GlobalObjectIdSignature, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryReadHex(id.AsSpan(32, 4), out var year) && year is >= 1 and <= 9999 &&
            TryReadHex(id.AsSpan(36, 2), out var month) && month is >= 1 and <= 12 &&
            TryReadHex(id.AsSpan(38, 2), out var day) && day >= 1 && day <= DateTime.DaysInMonth(year, month) &&
            id.All(Uri.IsHexDigit);
    }

    private static bool TryReadHex(ReadOnlySpan<char> value, out int result) =>
        int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result);
}
