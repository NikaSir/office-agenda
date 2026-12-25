namespace OutlookAgenda;

public partial class MainWindow
{
    private readonly MeetingReminderSchedule _reminderSchedule = new();
    private MeetingReminderWindow? _reminderWindow;

    private void UpdateMeetingReminders(DateTime now, CalendarSnapshot? snapshot)
    {
        var nowUtc = now.ToUniversalTime();
        var preferences = _preferences.Reminders;
        var lastDay = nowUtc.AddMinutes(preferences.FirstMinutes).ToLocalTime().Date;
        var days = Enumerable.Range(0, Math.Max(1, (lastDay - now.Date).Days + 1))
            .Select(offset => snapshot?.DayOn(now.Date.AddDays(offset)));
        var upcoming = MeetingReminderSchedule.Upcoming(days, nowUtc, CalendarDataMaximumAge, preferences);

        if (_reminderWindow is { } visible)
        {
            visible.SetPlacement(preferences.MonitorDeviceName, preferences.Corner);
            foreach (var card in visible.Cards.ToArray())
            {
                var appointment = card.Appointment;
                var current = snapshot is null ? appointment : snapshot.ResolveReminder(appointment, nowUtc, CalendarDataMaximumAge);
                if (current is null || current.IsAllDay || AgendaLayout.EndUtc(current) <= AgendaLayout.StartUtc(current))
                {
                    _reminderSchedule.Forget(appointment);
                    visible.Dismiss(card);
                    continue;
                }

                if (AgendaLayout.StartUtc(appointment) != AgendaLayout.StartUtc(current))
                {
                    _reminderSchedule.Forget(appointment);
                    if (MeetingReminderSchedule.GetNotice(current, nowUtc, preferences) is null)
                    {
                        visible.Dismiss(card);
                        continue;
                    }
                }

                card.UpdateAppointment(current, _isDark, _highContrast);
                card.UpdateCountdown(nowUtc);
            }
        }

        var due = _reminderSchedule.TakeDue(upcoming, nowUtc);
        if (due.Count == 0)
            return;

        var window = _reminderWindow ?? CreateMeetingReminderWindow(preferences);
        foreach (var notice in due)
        {
            if (!window.Cards.Any(card => AgendaLayout.SameOccurrence(card.Appointment, notice.Appointment)))
                window.AddReminder(notice.Appointment, nowUtc, _isDark, _highContrast);
        }
        if (!window.IsVisible)
            window.ShowPassively();
        PlayReminderSound(due.Any(notice => notice.Phase == MeetingReminderPhase.Final));
    }

    private MeetingReminderWindow CreateMeetingReminderWindow(AgendaReminderPreferences preferences)
    {
        var window = new MeetingReminderWindow(OpenMeetingLink) { ConferenceLabel = _preferences.ConferenceLabel };
        window.Closed += (_, _) => _reminderWindow = null;
        window.SetPlacement(preferences.MonitorDeviceName, preferences.Corner);
        _reminderWindow = window;
        return window;
    }

    private void RefreshMeetingReminderPlacement() => _reminderWindow?.PlaceOnMonitor();

    private void CloseMeetingReminders() => _reminderWindow?.Close();
}
