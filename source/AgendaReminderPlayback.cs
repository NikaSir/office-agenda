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

    internal static bool Play(AgendaReminderPreferences preferences, bool fallbackForUnavailableWave,
        Func<string, uint, bool> playback, Func<string?, bool> fileExists, bool final = false)
    {
        if (preferences.Sound == AgendaReminderSound.Silent)
            return false;

        if (preferences.Sound is AgendaReminderSound.WaveFile or AgendaReminderSound.OfficeTools)
        {
            var path = preferences.Sound == AgendaReminderSound.OfficeTools ? PresetPath(final) : preferences.WavePath;
            if (IsWavePath(path) && fileExists(path) && playback(path!, PlaybackFlags | FileName))
                return true;
            if (!fallbackForUnavailableWave)
                return false;
        }

        return playback(ReminderAlias, PlaybackFlags | Alias) || playback(StandardAlias, PlaybackFlags | Alias);
    }

    private static bool PlayWindowsSound(string name, uint flags) => PlaySound(name, IntPtr.Zero, flags);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string name, IntPtr module, uint flags);
}
