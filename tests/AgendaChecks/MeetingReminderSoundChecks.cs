using OutlookAgenda;

internal static class MeetingReminderSoundChecks
{
    internal static void Run(Action<string, bool> check)
    {
        string wave = Path.GetFullPath("reminder.wav");
        var calls = new List<string>();
        bool Play(string name, uint _) { calls.Add(name); return true; }
        bool FileAvailable(string? path) => path == wave;

        var defaults = AgendaReminderPreferences.Default;
        check("Silent reminders do not call the audio device",
            !AgendaReminderPlayback.Play(defaults, true, Play, FileAvailable) && calls.Count == 0);
        var selected = defaults with { Sound = AgendaReminderSound.WaveFile, WavePath = wave };
        check("A reminder plays its chosen WAV once",
            AgendaReminderPlayback.Play(selected, true, Play, FileAvailable) && calls.SequenceEqual([wave]));
        calls.Clear();
        check("Old settings retain the same sound for final notice", selected.ForFinal().Sound == selected.Sound && selected.ForFinal().WavePath == wave);
        var separate = selected with { FinalSound = AgendaReminderSound.Silent };
        check("An explicit silent final notice does not affect the preliminary notice", !AgendaReminderPlayback.Play(separate.ForFinal(), true, Play, FileAvailable) && separate.Sound == AgendaReminderSound.WaveFile && calls.Count == 0);
        calls.Clear();
        check("Preview reports an unavailable WAV without playing an unrelated sound",
            !AgendaReminderPlayback.Play(selected, false, Play, _ => false) && calls.Count == 0);
        check("Automatic reminders use the Windows signal if the chosen WAV disappears",
            AgendaReminderPlayback.Play(selected, true, Play, _ => false) && calls.SequenceEqual(["Notification.Reminder"]));
        calls.Clear();
        check("Windows reminders fall back to the standard system sound when their alias is unavailable",
            AgendaReminderPlayback.Play(defaults with { Sound = AgendaReminderSound.Windows }, true,
                (name, flags) => { Play(name, flags); return name == "SystemAsterisk"; }, FileAvailable) &&
            calls.SequenceEqual(["Notification.Reminder", "SystemAsterisk"]));
    }
}
