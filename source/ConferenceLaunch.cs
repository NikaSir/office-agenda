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

    internal static bool Open(Uri address, AgendaPreferences preferences, Func<string, bool> shellOpen)
    {
        if (TrueConfTarget(address, preferences) is { } target && shellOpen(target))
            return true;
        return shellOpen(address.OriginalString);
    }
}
