using System.Text.RegularExpressions;

namespace OutlookAgenda;

// Only documented TrueConf call identifiers and an explicitly configured server.
// Never trust a protocol, executable path or command arguments from a calendar item.
internal static class ConferenceLaunch
{
    internal static string NormalizeServer(string? value)
    {
        string host = (value ?? "").Trim().ToLowerInvariant();
        return host.Length <= 253 && Regex.IsMatch(host, @"\A[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?\z") &&
            Uri.CheckHostName(host) == UriHostNameType.Dns && host.Contains('.') ? host : "";
    }

    internal static string? TrueConfTarget(Uri address, AgendaPreferences preferences)
    {
        if (!preferences.PreferTrueConf || !address.IsAbsoluteUri)
            return null;
        string host = NormalizeServer(preferences.TrueConfServer);
        if (host.Length == 0 || !string.Equals(address.IdnHost, host, StringComparison.OrdinalIgnoreCase) ||
            address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp ||
            !address.IsDefaultPort || address.UserInfo.Length != 0 ||
            address.Query.Length != 0 || address.Fragment.Length != 0)
            return null;
        // Parse the original URL to avoid silently discarding encoded or normalized path components.
        var match = Regex.Match(address.OriginalString, @"\Ahttps?://" + Regex.Escape(host) +
            @"/c/([a-z0-9]{1,128})/?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success && preferences.TrueConfShortLinks)
            match = Regex.Match(address.OriginalString, @"\Ahttps?://" + Regex.Escape(host) +
                @"/([0-9]{1,32})/?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
            return null;
        // Vendor protocol: trueconf:\c\CID@server%23vcs. Do not pass account credentials.
        return @"trueconf:\c\" + match.Groups[1].Value + "@" + host + "%23vcs";
    }

    // Jitsi documents a host-qualified jitsi-meet:// link. Do not lose tokens,
    // settings fragments or tenant paths when converting an invitation.
    internal static string? JitsiTarget(Uri address, AgendaPreferences preferences)
    {
        if (!preferences.PreferJitsi || !address.IsAbsoluteUri)
            return null;
        var match = Regex.Match(address.OriginalString,
            @"\Ahttps://meet\.jit\.si/([a-z0-9][a-z0-9_-]{0,127})/?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
            return null;
        string room = match.Groups[1].Value;
        if (room.Equals("http-bind", StringComparison.OrdinalIgnoreCase) ||
            room.Equals("xmpp-websocket", StringComparison.OrdinalIgnoreCase) ||
            room.Equals("external_api", StringComparison.OrdinalIgnoreCase))
            return null;
        return "jitsi-meet://meet.jit.si/" + room;
    }

    internal static string? NativeTarget(Uri address, AgendaPreferences preferences) =>
        TrueConfTarget(address, preferences) ?? JitsiTarget(address, preferences);

    internal static bool Open(Uri address, AgendaPreferences preferences, Func<string, bool> shellOpen)
    {
        if (NativeTarget(address, preferences) is { } target && shellOpen(target))
            return true;
        return shellOpen(address.OriginalString);
    }
}
