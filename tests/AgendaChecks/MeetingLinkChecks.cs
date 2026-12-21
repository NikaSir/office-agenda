namespace OutlookAgenda;

internal static class MeetingLinkChecks
{
    public static void Run(Action<string, bool> check)
    {
        const string joinUrl = "https://video.example.com:8443/c/session%20name?key=a%2Bb#join";
        var day = new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
        var meeting = new CalendarAppointment("meeting", "store", "Meeting", joinUrl,
            day.AddHours(13.5), day.AddHours(14), false, false);

        check("Meeting URL keeps its port, escaped path, query and fragment",
            meeting.GetMeetingLink()?.AbsoluteUri == joinUrl);
        check("Meeting URL accepts padding and HTTP",
            (meeting with { Location = "  HTTP://video.example.com/room  " }).GetMeetingLink()?.AbsoluteUri
                == "http://video.example.com/room");
        check("Meeting URL accepts an explicit ВКС label",
            new[] { $"ВКС {joinUrl}", $"вкс: {joinUrl}", $"ВКС:{joinUrl}", $"ВКС\u00A0{joinUrl}" }
                .All(location => (meeting with { Location = location }).GetMeetingLink()?.AbsoluteUri == joinUrl));
        check("Meeting URL supplies its canonical domain for the menu",
            (meeting with { Location = "https://bücher.example/room" }).GetMeetingLink()?.IdnHost
                == "xn--bcher-kva.example" && meeting.GetMeetingLink()?.IdnHost == "video.example.com");
        check("Non-URL meeting places remain plain text",
            new[] { "", "Conference Room A", "Join at https://video.example.com/room", "//video.example.com/room",
                "ВКС: Переговорная", $"ВКС{joinUrl}" }
                .All(location => (meeting with { Location = location }).GetMeetingLink() is null));
        check("Private meetings never disclose the join URL",
            (meeting with { IsPrivate = true }).GetMeetingLink() is null);
        check("Non-web schemes cannot be opened as meeting links",
            new[] { "file:///C:/Windows", "javascript:alert(1)", "mailto:host@example.com", "msteams://join/room" }
                .All(location => (meeting with { Location = location }).GetMeetingLink() is null));
        check("Malformed, ambiguous and credential-bearing meeting links are rejected",
            new[]
            {
                "https:/", "https://", "https://account:secret@video.example.com/room",
                "https://video.example.com/first second", "https://video.example.com/first\nsecond",
                @"https://video.example.com\second", $"ВКС: {joinUrl} https://video.example.com/second",
                "ВКС: https://account:secret@video.example.com/room"
            }.All(location => (meeting with { Location = location }).GetMeetingLink() is null));

        const string conferenceHost = "tc.meetings.example";
        const string conferenceUrl = "https://tc.meetings.example/c/12345";
        const string joinInstruction = "Для доступа через браузер перейдите по ссылке:";
        string[] allowedDomains = [conferenceHost];
        var knownDomains = ConferenceDomains.NormalizeAll([" TC.MEETINGS.EXAMPLE ", conferenceUrl, "*.example"]);
        check("Conference domains accept a pasted URL, normalize case, and reject wildcard entries",
            ConferenceDomains.Normalize(conferenceUrl) == conferenceHost && knownDomains.SequenceEqual(allowedDomains));
        check("Conference links in a browser invitation are read from the same or following line",
            MeetingBodyLink.Find($"{joinInstruction}\t {conferenceUrl}", allowedDomains)?.AbsoluteUri == conferenceUrl &&
            MeetingBodyLink.Find($"{joinInstruction}\r\n{conferenceUrl}", allowedDomains)?.AbsoluteUri == conferenceUrl);
        check("A join instruction on the preceding line identifies the conference among several links",
            MeetingBodyLink.Find($"Ранее https://{conferenceHost}/c/54321\r\n{joinInstruction}\r\n{conferenceUrl}",
                allowedDomains)?.AbsoluteUri == conferenceUrl);
        check("Conference anchor targets in HTML keep their decoded query",
            MeetingBodyLink.Find(null, allowedDomains,
                $"<p>{joinInstruction} <a href='{conferenceUrl}?x=1&amp;y=2'>Подключиться</a></p>")?.AbsoluteUri ==
            $"{conferenceUrl}?x=1&y=2");
        check("No configured domain means descriptions do not provide conference links",
            MeetingBodyLink.Find($"{joinInstruction}\t {conferenceUrl}", [],
                $"<a href='{conferenceUrl}'>Подключиться</a>") is null);
        check("Description links from ordinary, sibling, or spoofed domains are ignored",
            new[] { "https://docs.example/notes", "https://sub.tc.meetings.example/c/12345",
                "https://tc.meetings.example.evil.example/c/12345" }.All(url =>
                MeetingBodyLink.Find($"{joinInstruction}\t {url}", allowedDomains) is null));
        check("Help links are ignored even on a configured conference domain",
            MeetingBodyLink.Find($"Справка https://{conferenceHost}/help/index", allowedDomains) is null);

        var descriptionMeeting = meeting with { Location = "ВКС", ConferenceUrl = conferenceUrl };
        check("A validated description link is used when the location contains only a label",
            descriptionMeeting.GetMeetingLink()?.AbsoluteUri == conferenceUrl);
        check("A location link takes precedence over a description link",
            (descriptionMeeting with { Location = joinUrl }).GetMeetingLink()?.AbsoluteUri == joinUrl);
        check("Private meetings never expose a cached description link",
            (descriptionMeeting with { IsPrivate = true }).GetMeetingLink() is null);

        var dayBlock = AgendaTimelineLayout.Build([meeting], day, TimeZoneInfo.Utc).Blocks.Single();
        var workBlock = AgendaTimelineLayout.Build([meeting], day, TimeZoneInfo.Utc, AgendaWorkHours.Default)
            .Blocks.Single();
        check("The link row fits a half-hour block on both timeline views",
            new[] { dayBlock, workBlock }.All(block => AgendaTimelineLayout.CanShowMeetingLink(
                (block.EndMinute - block.StartMinute) * AgendaTimelineLayout.PixelsPerMinute)));
        check("Blocks too short for the link row use the context menu threshold",
            !AgendaTimelineLayout.CanShowMeetingLink(2) && !AgendaTimelineLayout.CanShowMeetingLink(25)
            && !AgendaTimelineLayout.CanShowMeetingLink(31.99) && AgendaTimelineLayout.CanShowMeetingLink(32));
    }

}
