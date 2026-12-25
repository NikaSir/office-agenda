using System.IO;
using System.Runtime.InteropServices;

namespace OutlookAgenda;

internal static class AgendaReminderPlayback
{
    private const uint Asynchronous = 0x0001;
    private const uint NoDefault = 0x0002;
    private const uint Alias = 0x00010000;
    private const uint FileName = 0x00020000;
    private const uint SystemAudio = 0x00200000;
    private const uint PlaybackFlags = Asynchronous | NoDefault | SystemAudio;
    private const string ReminderAlias = "Notification.Reminder";
    private const string StandardAlias = "SystemAsterisk";

    internal static bool IsWavePath(string? path) => path is not null && Path.IsPathFullyQualified(path) &&
        string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase);

    internal static bool Preview(AgendaReminderPreferences preferences) =>
        Play(preferences, fallbackForUnavailableWave: false, PlayWindowsSound, File.Exists);

    internal static void Notify(AgendaReminderPreferences preferences, bool final = false) =>
        Play(final ? preferences.ForFinal() : preferences, fallbackForUnavailableWave: true, PlayWindowsSound, File.Exists, final);

    internal static string? PresetPath(bool final)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "Office Tools", "Sound", final ? "MeetingNow.wav" : "MeetingReminder.wav");
    }

    internal static string? PresetPath(AgendaReminderSound sound, bool final) => sound switch
    {
        AgendaReminderSound.OfficeTools => PresetPath(final),
        AgendaReminderSound.MeetingReminder => PresetPath(false),
        AgendaReminderSound.MeetingNow => PresetPath(true),
        AgendaReminderSound.NewMail => MailPresetPath("NewMail.wav"),
        AgendaReminderSound.UrgentMail => MailPresetPath("UrgentMail.wav"),
        _ => null
    };

    private static string? MailPresetPath(string name)
    {
        var reminder = PresetPath(false);
        return reminder is null ? null : Path.Combine(Path.GetDirectoryName(reminder)!, name);
    }

    internal static string WindowsAlias(AgendaReminderSound sound) => sound switch
    {
        AgendaReminderSound.WindowsMail => "MailBeep",
        AgendaReminderSound.WindowsNotification => "Notification.Default",
        AgendaReminderSound.WindowsMessage => "Notification.IM",
        AgendaReminderSound.WindowsInfo => StandardAlias,
        _ => ReminderAlias
    };

    internal static bool Play(AgendaReminderPreferences preferences, bool fallbackForUnavailableWave,
        Func<string, uint, bool> playback, Func<string?, bool> fileExists, bool final = false)
    {
        if (preferences.Sound == AgendaReminderSound.Silent)
            return false;

        var preset = PresetPath(preferences.Sound, final);
        if (preferences.Sound is AgendaReminderSound.WaveFile or AgendaReminderSound.OfficeTools or
            AgendaReminderSound.NewMail or AgendaReminderSound.UrgentMail or AgendaReminderSound.MeetingReminder or AgendaReminderSound.MeetingNow)
        {
            var path = preferences.Sound == AgendaReminderSound.WaveFile ? preferences.WavePath : preset;
            if (IsWavePath(path) && fileExists(path) && playback(path!, PlaybackFlags | FileName))
                return true;
            if (!fallbackForUnavailableWave)
                return false;
        }

        var alias = WindowsAlias(preferences.Sound);
        return playback(alias, PlaybackFlags | Alias) ||
            (alias != StandardAlias && playback(StandardAlias, PlaybackFlags | Alias));
    }

    private static bool PlayWindowsSound(string name, uint flags) => PlaySound(name, IntPtr.Zero, flags);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string name, IntPtr module, uint flags);
}
