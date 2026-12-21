namespace OutlookAgenda;

internal enum MeetingReminderPhase { First, Second, Final }

internal readonly record struct MeetingReminderNotice(CalendarAppointment Appointment, MeetingReminderPhase Phase);

internal sealed class MeetingReminderSchedule
{
    private readonly List<MeetingReminderNotice> _shown = [];

    internal static IReadOnlyList<MeetingReminderNotice> Upcoming(IEnumerable<CalendarDay?> days,
        DateTime nowUtc, TimeSpan maximumAge, AgendaReminderPreferences preferences)
    {
        return days.SelectMany(day => FreshAppointments(day, nowUtc, maximumAge))
            .Select(item => GetNotice(item, nowUtc, preferences))
            .Where(item => item.HasValue)
            .Select(item => item.GetValueOrDefault())
            .OrderBy(item => AgendaLayout.StartUtc(item.Appointment))
            .ToArray();
    }

    internal IReadOnlyList<MeetingReminderNotice> TakeDue(IReadOnlyList<MeetingReminderNotice> upcoming, DateTime nowUtc)
    {
        _shown.RemoveAll(item => nowUtc - AgendaLayout.StartUtc(item.Appointment) > TimeSpan.FromDays(1));
        return upcoming.Where(MarkIfNew).ToArray();
    }

    internal void Forget(CalendarAppointment appointment) =>
        _shown.RemoveAll(item => Matches(item.Appointment, appointment));

    private bool MarkIfNew(MeetingReminderNotice notice)
    {
        int index = _shown.FindIndex(item => Matches(item.Appointment, notice.Appointment));
        if (index < 0)
        {
            _shown.Add(notice);
            return true;
        }

        // If reading resumed after an earlier threshold, record only the current
        // phase. A reload or a change to the threshold cannot replay older phases.
        var previous = _shown[index];
        if (AgendaLayout.StartUtc(previous.Appointment) == AgendaLayout.StartUtc(notice.Appointment) &&
            notice.Phase.CompareTo(previous.Phase) <= 0)
            return false;

        _shown[index] = notice;
        return true;
    }

    private static bool Matches(CalendarAppointment previous, CalendarAppointment current) =>
        AgendaLayout.SameOccurrence(previous, current) || CalendarSnapshot.IsSameDatedException(previous, current);

    internal static MeetingReminderNotice? GetNotice(CalendarAppointment appointment, DateTime nowUtc,
        AgendaReminderPreferences preferences)
    {
        var startUtc = AgendaLayout.StartUtc(appointment);
        var remaining = startUtc - nowUtc;
        if (appointment.IsCanceled || appointment.IsAllDay || remaining <= TimeSpan.Zero ||
            remaining > TimeSpan.FromMinutes(preferences.FirstMinutes) || AgendaLayout.EndUtc(appointment) <= startUtc)
        {
            return null;
        }

        var phase = remaining <= TimeSpan.FromMinutes(AgendaReminderPreferences.LastMinutes) ? MeetingReminderPhase.Final
            : remaining <= TimeSpan.FromMinutes(preferences.SecondMinutes) ? MeetingReminderPhase.Second
            : MeetingReminderPhase.First;
        return new MeetingReminderNotice(appointment, phase);
    }

    private static IReadOnlyList<CalendarAppointment> FreshAppointments(
        CalendarDay? day, DateTime nowUtc, TimeSpan maximumAge)
    {
        if (day is not { IsPartial: false, LastCompleteReadAt: { } readAt } || readAt > nowUtc ||
            nowUtc - readAt > maximumAge)
        {
            return [];
        }
        return day.Appointments;
    }
}
