using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace OutlookAgenda;

internal static class MeetingBodyLink
{
    private const int MaximumBodyLength = 64 * 1024;
    private const int MaximumUrlLength = 8192;
    private const int MaximumContextLength = 180;
    private const RegexOptions MatchOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
        RegexOptions.NonBacktracking | RegexOptions.IgnorePatternWhitespace;

    private static readonly Regex WebUrls = new("""\bhttps?://[^\s\p{Cc}<>"«»“”]+""", MatchOptions);
    private static readonly Regex JoinHint = new("""
        \b(?:
            для\s+доступа\s+через\s+браузер[,\s]+перейдите\s+по\s+ссылке
            | ссылк[аиу]\s+(?:для\s+подключения|на\s+(?:вкс|видеоконференцию|встречу|собрание))
            | (?:подключиться|присоединиться)(?:\s+к\s+(?:вкс|видеоконференции|встрече|собранию|совещанию))?(?:\s+сейчас)?
            | (?:перейти|войти)\s+в\s+(?:вкс|видеоконференцию|онлайн-встречу)
            | вкс | видеоконференция
            | join\s+(?:(?:the\s+)?(?:microsoft\s+teams\s+)?meeting|(?:via|in)\s+(?:a\s+|your\s+)?browser|now)
        )\b[\s:;,—–\-\[(<«“"']*\z
        """, MatchOptions);
    private static readonly Regex OtherLinkLabel = new("""
        \b(?:справк\w*|поддержк\w*|отпис\w*|помощ\w*|документ\w*|конфиденциальност\w*|
            privacy|unsubscribe|support|help|faq|documents?|documentation)\b
        """, MatchOptions);
    private static readonly Regex OtherLinkPath = new("""
        /(?:help|support|faq|docs|documentation|privacy(?:-policy)?|unsubscribe|opt-out|terms)(?:[/\.]|\z)
        """, MatchOptions);
    private static readonly Regex HtmlParts = new("""
        (?<comment><!--[\s\S]*?(?:-->|\z))
        | <(?<end>/)?(?<tag>[a-z][a-z0-9:-]*)(?<attributes>(?:"[^"]*"|'[^']*'|[^"'<>])*)>
        | (?<text>[^<]+|<)
        """, MatchOptions);
    private static readonly Regex HtmlAttributes = new("""
        (?<name>[^\s=/"'<>]+)(?:\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s="'<>`]+)))?
        """, MatchOptions);
    private static readonly Regex SignatureLine = new("""
        ^[^\S\n]*(?:--|(?:с[^\S\n]+уважением|(?:best[^\S\n]+|kind[^\S\n]+)?regards|sincerely)(?:[,.:!][^\n]*)?)[^\S\n]*$
        """, MatchOptions | RegexOptions.Multiline);

    internal static Uri? Find(string? body, IReadOnlyList<string> domains, string? html = null)
    {
        if (domains.Count == 0)
            return null;

        var candidates = new Candidates(domains);
        if (!string.IsNullOrEmpty(body))
        {
            string text = Limit(body).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            AddTextLinks(text, body.Length > MaximumBodyLength, candidates);
        }
        if (!string.IsNullOrEmpty(html))
            AddHtmlLinks(Limit(html), html.Length > MaximumBodyLength, candidates);

        return candidates.Result;
    }

    private static string Limit(string text) => text.Length <= MaximumBodyLength ? text : text[..MaximumBodyLength];

    private static void AddTextLinks(string text, bool truncated, Candidates candidates,
        IReadOnlyList<(string Address, int Start, int Length)>? anchors = null)
    {
        int nextAnchor = 0;
        int signature = SignatureStart(text);
        foreach (Match match in WebUrls.Matches(text))
        {
            int end = match.Index + match.Length;
            if (match.Length > MaximumUrlLength || (truncated && end == text.Length))
                continue;

            // Text inside a hyperlink is a label, which can differ from its destination.
            if (anchors is not null)
            {
                while (nextAnchor < anchors.Count && anchors[nextAnchor].Start + anchors[nextAnchor].Length <= match.Index)
                    nextAnchor++;
                if (nextAnchor < anchors.Count && anchors[nextAnchor].Start < end)
                    continue;
            }

            bool quoted = match.Index > 0 && text[match.Index - 1] == '\'';
            candidates.Add(TrimTextLink(match.Value, quoted), ContextBefore(text, match.Index),
                inSignature: match.Index > signature);
        }
    }

    private static void AddHtmlLinks(string html, bool truncated, Candidates candidates)
    {
        var text = new StringBuilder(html.Length);
        var links = new List<(string Address, int Start, int Length)>();
        string? hiddenTag = null;
        string? href = null;
        int anchorStart = 0;
        foreach (Match part in HtmlParts.Matches(html))
        {
            if (part.Groups["comment"].Success)
                continue;

            string tag = part.Groups["tag"].Value.ToLowerInvariant();
            bool end = part.Groups["end"].Success;
            if (hiddenTag is not null)
            {
                if (end && tag == hiddenTag)
                    hiddenTag = null;
                continue;
            }
            if (!end && tag is "head" or "script" or "style" or "template")
            {
                hiddenTag = tag;
                continue;
            }
            if (tag == "a")
            {
                if (end)
                {
                    if (href is not null)
                        links.Add((href, anchorStart, text.Length - anchorStart));
                    href = null;
                }
                else
                {
                    href = ReadHref(part.Groups["attributes"].Value);
                    anchorStart = text.Length;
                }
                continue;
            }
            if (tag is "br" or "p" or "div" or "li" or "td" or "tr" or "blockquote")
            {
                if (text.Length > 0 && text[^1] != '\n')
                    text.Append('\n');
                continue;
            }
            if (tag.Length == 0)
            {
                string fragment = WebUtility.HtmlDecode(part.Value).Replace('\r', ' ').Replace('\n', ' ');
                text.Append(text.Length == 0 || text[^1] == '\n' ? fragment.TrimStart() : fragment);
            }
        }

        string visible = text.ToString();
        int signature = SignatureStart(visible);
        foreach (var link in links)
            candidates.Add(link.Address, ContextBefore(visible, link.Start), visible.AsSpan(link.Start, link.Length),
                inSignature: link.Start > signature);
        AddTextLinks(visible, truncated, candidates, links);
    }

    private static int SignatureStart(string text)
    {
        var marker = SignatureLine.Match(text);
        return marker.Success ? marker.Index : text.Length;
    }

    private static string? ReadHref(string attributes)
    {
        foreach (Match attribute in HtmlAttributes.Matches(attributes))
        {
            if (attribute.Groups["name"].Value.Equals("href", StringComparison.OrdinalIgnoreCase))
                return WebUtility.HtmlDecode(attribute.Groups["value"].Value).Trim();
        }
        return null;
    }

    private static ReadOnlySpan<char> ContextBefore(string text, int start)
    {
        var context = text.AsSpan(Math.Max(0, start - MaximumContextLength), Math.Min(start, MaximumContextLength));
        int previousBreak = context.LastIndexOf('\n');
        var line = context[(previousBreak + 1)..];
        if (previousBreak < 0 || !line.Trim().TrimStart("[<(«“\"'").Trim().IsEmpty)
            return line;

        var previousLine = context[..previousBreak];
        return previousLine[(previousLine.LastIndexOf('\n') + 1)..];
    }

    private static string TrimTextLink(string value, bool quoted)
    {
        var text = value.AsSpan();
        var link = text.TrimEnd(".,:!?");
        if (quoted && !link.IsEmpty && link[^1] == '\'')
            return link[..^1].ToString();

        int beforeBrackets = link.Length;
        int parentheses = link.Count(')') - link.Count('(');
        int brackets = link.Count(']') - link.Count('[');
        int braces = link.Count('}') - link.Count('{');
        while (!link.IsEmpty)
        {
            if (link[^1] == ')' && parentheses > 0)
                parentheses--;
            else if (link[^1] == ']' && brackets > 0)
                brackets--;
            else if (link[^1] == '}' && braces > 0)
                braces--;
            else
                break;

            link = link[..^1];
        }

        // A trailing character can be part of a query value or fragment.
        return link.Length < beforeBrackets || text.IndexOfAny('?', '#', ';') < 0 ? link.ToString() : value;
    }

    private sealed class Candidates(IReadOnlyList<string> domains)
    {
        private readonly HashSet<string> _domains = new(domains, StringComparer.OrdinalIgnoreCase);
        private Uri? _url;
        private bool _preferred;
        private bool _ambiguous;

        public Uri? Result => _ambiguous ? null : _url;

        public void Add(string text, ReadOnlySpan<char> context, ReadOnlySpan<char> label = default,
            bool inSignature = false)
        {
            if (text.Length > MaximumUrlLength || CalendarAppointment.ParseHttpLink(text) is not { } address ||
                !_domains.Contains(address.IdnHost.TrimEnd('.')) ||
                OtherLinkLabel.IsMatch(label) || OtherLinkPath.IsMatch(Uri.UnescapeDataString(address.AbsolutePath)))
            {
                return;
            }

            bool preferred = JoinHint.IsMatch(label) || JoinHint.IsMatch(context);
            if (!preferred && (inSignature || OtherLinkLabel.IsMatch(context)))
                return;

            if (_url is null || (preferred && !_preferred))
            {
                _url = address;
                _preferred = preferred;
                _ambiguous = false;
            }
            else if (preferred == _preferred && !_url.AbsoluteUri.Equals(address.AbsoluteUri, StringComparison.Ordinal))
            {
                _ambiguous = true;
            }
        }
    }
}
