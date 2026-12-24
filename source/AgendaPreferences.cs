using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OutlookAgenda;

internal enum AgendaViewMode { Timeline, List, WorkHours }
internal enum AgendaAppearance { NikaS, Classic }
internal enum AgendaColorMode { System, Light, Dark }

internal readonly record struct AgendaWorkHours(TimeOnly Start, TimeOnly End)
{
    public static AgendaWorkHours Default { get; } = new(new TimeOnly(9, 0), new TimeOnly(18, 0));

    [JsonIgnore]
    public bool IsValid => Start < End;
}

internal readonly record struct AgendaLunchBreak(TimeOnly Start, TimeOnly End)
{
    public static AgendaLunchBreak Default { get; } = new(new TimeOnly(13, 0), new TimeOnly(14, 0));

    [JsonIgnore]
    public bool IsValid => Start < End;
}

internal readonly record struct AgendaWindowLocation(string MonitorDeviceName, int Left, int Top);

internal sealed record AgendaPreferences
{
    private static readonly string PreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Office Tools", "OfficeAgenda", "settings.json");
    // Read an existing profile on upgrade without overwriting the old version’s settings.
    private static readonly string LegacyPreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NikaS", "OutlookAgenda", "settings.json");

    public DockSide Side { get; set; } = DockSide.Right;
    public DockMode Mode { get; set; } = DockMode.Pinned;
    public AgendaViewMode ViewMode { get; set; } = AgendaViewMode.Timeline;
    public AgendaAppearance Appearance { get; set; } = AgendaAppearance.NikaS;
    public AgendaColorMode ColorMode { get; set; } = AgendaColorMode.System;
    public int CalendarScale { get; set; } = AgendaCalendarScale.Default;
    public int SettingsWidth { get; set; }
    public int SettingsHeight { get; set; }
    public AgendaWindowLocation? SettingsLocation { get; set; }
    public AgendaWorkHours WorkHours { get; set; } = AgendaWorkHours.Default;
    public AgendaLunchBreak LunchBreak { get; set; } = AgendaLunchBreak.Default;
    public int Rows { get; set; } = 1;
    public double BackgroundOpacity { get; set; } = 0.86;
    public double Width { get; set; } = 376;
    public double Height { get; set; } = 704;
    public string? MonitorDeviceName { get; set; }
    public AgendaReminderPreferences Reminders { get; set; } = AgendaReminderPreferences.Default;
    public bool PreferTrueConf { get; set; } = true;
    public bool PreferJitsi { get; set; } = true;
    public string TrueConfServer { get; set; } = "";
    public bool TrueConfShortLinks { get; set; }
    // Null represents the old scalar format; an empty array never resurrects a removed endpoint.
    public TrueConfEndpoint[]? TrueConfServers { get; set; }
    [JsonIgnore]
    internal TrueConfEndpoint[] ConfiguredTrueConfServers =>
        ConferenceLaunch.NormalizeServers(TrueConfServers, TrueConfServer, TrueConfShortLinks);
    [JsonIgnore]
    internal string[] EffectiveConferenceDomains =>
        OutlookAgenda.ConferenceDomains.NormalizeAll(ConferenceDomains)
            .Concat(ConfiguredTrueConfServers.Select(server => server.Host))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public string[] ConferenceDomains { get; set; } = OutlookAgenda.ConferenceDomains.CreateDefaults();
    public ConferenceOwner[] ConferenceOwners { get; set; } = [];

    [JsonIgnore]
    internal ConferenceOwner[] ConfiguredConferenceOwners =>
        OutlookAgenda.ConferenceDomains.NormalizeOwners(ConferenceOwners,
            OutlookAgenda.ConferenceDomains.NormalizeAll(ConferenceDomains));

    // The host is taken from the already validated meeting URL, never from display text.
    internal string ConferenceLabel(Uri address)
    {
        const string generic = "Открыть ВКС";
        var host = OutlookAgenda.ConferenceDomains.Normalize(address.IdnHost);
        if (host is null) return generic;
        var server = ConfiguredTrueConfServers.FirstOrDefault(entry =>
            string.Equals(entry.Host, host, StringComparison.OrdinalIgnoreCase));
        var owner = server is not null
            ? OutlookAgenda.ConferenceDomains.NormalizeOwner(server.Organization)
            : ConfiguredConferenceOwners.FirstOrDefault(entry =>
                string.Equals(entry.Domain, host, StringComparison.OrdinalIgnoreCase))?.Owner;
        return string.IsNullOrEmpty(owner) ? generic : $"{generic} с {owner}";
    }

    public static AgendaPreferences Load() => Load(PreferencesPath, LegacyPreferencesPath);

    internal static AgendaPreferences Load(string currentPath, string legacyPath) =>
        Load(File.Exists(currentPath) ? currentPath : legacyPath);

    internal static AgendaPreferences Load(string path)
    {
        try
        {
            var preferences = JsonSerializer.Deserialize<AgendaPreferences>(
                File.ReadAllText(path)) ?? new AgendaPreferences();
            return preferences with
            {
                Side = Enum.IsDefined(preferences.Side) ? preferences.Side : DockSide.Right,
                Mode = Enum.IsDefined(preferences.Mode) ? preferences.Mode : DockMode.Pinned,
                ViewMode = Enum.IsDefined(preferences.ViewMode) ? preferences.ViewMode : AgendaViewMode.Timeline,
                Appearance = Enum.IsDefined(preferences.Appearance) ? preferences.Appearance : AgendaAppearance.NikaS,
                ColorMode = Enum.IsDefined(preferences.ColorMode) ? preferences.ColorMode : AgendaColorMode.System,
                CalendarScale = AgendaCalendarScale.Normalize(preferences.CalendarScale),
                SettingsWidth = Math.Clamp(preferences.SettingsWidth, 0, 4096),
                SettingsHeight = Math.Clamp(preferences.SettingsHeight, 0, 4096),
                SettingsLocation = preferences.SettingsLocation is { } location &&
                    !string.IsNullOrWhiteSpace(location.MonitorDeviceName)
                    ? location with { Left = Math.Clamp(location.Left, 0, 65535), Top = Math.Clamp(location.Top, 0, 65535) }
                    : null,
                WorkHours = preferences.WorkHours.IsValid ? preferences.WorkHours : AgendaWorkHours.Default,
                LunchBreak = preferences.LunchBreak.IsValid ? preferences.LunchBreak : AgendaLunchBreak.Default,
                Rows = Math.Clamp(preferences.Rows, 1, 3),
                BackgroundOpacity = Math.Clamp(preferences.BackgroundOpacity, 0.35, 1),
                Width = Math.Clamp(preferences.Width, 310, 1500),
                Height = Math.Clamp(preferences.Height, 280, 3000),
                Reminders = preferences.Reminders.Normalize(),
                ConferenceDomains = OutlookAgenda.ConferenceDomains.NormalizeAll(preferences.ConferenceDomains),
                ConferenceOwners = preferences.ConfiguredConferenceOwners,
                TrueConfServer = ConferenceLaunch.NormalizeServer(preferences.TrueConfServer),
                TrueConfServers = preferences.ConfiguredTrueConfServers,
                MonitorDeviceName = string.IsNullOrWhiteSpace(preferences.MonitorDeviceName)
                    ? null : preferences.MonitorDeviceName
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AgendaPreferences();
        }
    }

    public void Save() => Save(PreferencesPath);

    internal void Save(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
