namespace OutlookAgenda;

internal enum AgendaReminderCorner { BottomRight, BottomLeft, TopRight, TopLeft }
internal enum AgendaReminderSound { Silent, Windows, WaveFile, OfficeTools, WindowsMail, WindowsNotification, WindowsMessage, WindowsInfo, NewMail, UrgentMail, MeetingReminder, MeetingNow }

internal readonly record struct AgendaReminderPreferences(int FirstMinutes, int SecondMinutes,
    string? MonitorDeviceName, AgendaReminderCorner Corner, AgendaReminderSound Sound, string? WavePath,
    AgendaReminderSound? FinalSound = null, string? FinalWavePath = null)
{
    internal const int MaximumMinutes = 1440;
    internal const int LastMinutes = 1;
    internal static AgendaReminderPreferences Default { get; } = new(15, 5, null, AgendaReminderCorner.BottomRight,
        AgendaReminderSound.Silent, null);

    internal AgendaReminderSound EffectiveFinalSound => FinalSound ?? Sound;
    internal string? EffectiveFinalWavePath => FinalSound.HasValue ? FinalWavePath : WavePath;
    internal AgendaReminderPreferences ForFinal() => this with { Sound = EffectiveFinalSound, WavePath = EffectiveFinalWavePath };
    internal bool HasOrderedTimes => SecondMinutes > LastMinutes && FirstMinutes > SecondMinutes &&
        FirstMinutes <= MaximumMinutes;

    internal AgendaReminderPreferences Normalize() => this with
    {
        FirstMinutes = HasOrderedTimes ? FirstMinutes : Default.FirstMinutes,
        SecondMinutes = HasOrderedTimes ? SecondMinutes : Default.SecondMinutes,
        MonitorDeviceName = string.IsNullOrWhiteSpace(MonitorDeviceName) ? null : MonitorDeviceName,
        Corner = Enum.IsDefined(Corner) ? Corner : Default.Corner,
        Sound = Enum.IsDefined(Sound) ? Sound : Default.Sound,
        WavePath = string.IsNullOrWhiteSpace(WavePath) ? null : WavePath,
        FinalSound = FinalSound is { } sound && Enum.IsDefined(sound) ? sound : null,
        FinalWavePath = string.IsNullOrWhiteSpace(FinalWavePath) ? null : FinalWavePath
    };
}
