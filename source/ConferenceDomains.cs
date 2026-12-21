namespace OutlookAgenda;

internal static class ConferenceDomains
{

    internal static string[] CreateDefaults() =>
    [
        "meet.google.com",
        "vcs.imind.ru",
        "my.mts-link.ru",
        "events.webinar.ru",
        "telemost.yandex.ru",
        "meet.jit.si"
    ];

    internal static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var value = text.Trim();
        var address = CalendarAppointment.ParseHttpLink(value.Contains("://", StringComparison.Ordinal)
            ? value : $"https://{value}");
        return address is { HostNameType: UriHostNameType.Dns }
            ? address.IdnHost.TrimEnd('.').ToLowerInvariant()
            : null;
    }

    internal static string[] NormalizeAll(IEnumerable<string?>? values) => values is null ? CreateDefaults()
        : values.Select(Normalize).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
