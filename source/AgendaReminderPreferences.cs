namespace OutlookAgenda;

internal enum AgendaReminderCorner { BottomRight, BottomLeft, TopRight, TopLeft }
internal enum AgendaReminderSound { Silent, Windows, WaveFile }

internal readonly record struct AgendaReminderPreferences(int FirstMinutes, int SecondMinutes,
    string? MonitorDeviceName, AgendaReminderCorner Corner, AgendaReminderSound Sound, string? WavePath)
{
    internal const int MaximumMinutes = 1440;
    internal const int LastMinutes = 1;
    internal static AgendaReminderPreferences Default { get; } = new(15, 5, null, AgendaReminderCorner.BottomRight,
        AgendaReminderSound.Silent, null);

    internal bool HasOrderedTimes => SecondMinutes > LastMinutes && FirstMinutes > SecondMinutes &&
        FirstMinutes <= MaximumMinutes;

    internal AgendaReminderPreferences Normalize() => this with
    {
        FirstMinutes = HasOrderedTimes ? FirstMinutes : Default.FirstMinutes,
        SecondMinutes = HasOrderedTimes ? SecondMinutes : Default.SecondMinutes,
        MonitorDeviceName = string.IsNullOrWhiteSpace(MonitorDeviceName) ? null : MonitorDeviceName,
        Corner = Enum.IsDefined(Corner) ? Corner : Default.Corner,
        Sound = Enum.IsDefined(Sound) ? Sound : Default.Sound,
        WavePath = string.IsNullOrWhiteSpace(WavePath) ? null : WavePath
    };
}
