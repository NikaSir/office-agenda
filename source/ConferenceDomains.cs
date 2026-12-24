namespace OutlookAgenda;

internal sealed record ConferenceOwner(string Domain, string Owner);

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

    internal static string NormalizeOwner(string? value) =>
        string.Join(" ", (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(part => new string(part.Where(character => !char.IsControl(character)).ToArray()))
            .Where(part => part.Length > 0));

    internal static ConferenceOwner[] NormalizeOwners(IEnumerable<ConferenceOwner?>? owners, IEnumerable<string> domains)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var owner in owners ?? [])
        {
            if (owner is null || Normalize(owner.Domain) is not { } domain) continue;
            var label = NormalizeOwner(owner.Owner);
            if (label.Length != 0) labels.TryAdd(domain, label);
        }
        return domains.Where(labels.ContainsKey).Select(domain => new ConferenceOwner(domain, labels[domain])).ToArray();
    }

    internal static string[] NormalizeAll(IEnumerable<string?>? values) => values is null ? CreateDefaults()
        : values.Select(Normalize).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
