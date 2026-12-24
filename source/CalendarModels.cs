using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace OutlookAgenda;

public sealed record CalendarAppointment(
    string EntryId,
    string StoreId,
    string Subject,
    string Location,
    DateTime Start,
    DateTime End,
    bool IsAllDay,
    bool IsPrivate)
{
    internal const string GlobalObjectIdSignature = "040000008200E00074C5B7101A82E008";
    private readonly AttendeeList _attendees = AttendeeList.EmptyAttendees;

    public DateTime StartUtc { get; init; } = Start.ToUniversalTime();
    public DateTime EndUtc { get; init; } = End.ToUniversalTime();
    public uint? CategoryColor { get; init; }
    public IReadOnlyList<string> Attendees
    {
        get => IsPrivate ? AttendeeList.EmptyAttendees : _attendees;
        init => _attendees = !IsPrivate && value is { Count: > 0 }
            ? new AttendeeList(value.ToArray()) : AttendeeList.EmptyAttendees;
    }

    [JsonInclude]
    internal string GlobalId { get; init; } = string.Empty;

    [JsonInclude]
    internal bool IsRecurring { get; init; }

    [JsonInclude]
    internal bool IsCanceled { get; init; }

    [JsonInclude]
    internal string ConferenceUrl { get; init; } = string.Empty;

    internal Uri? GetMeetingLink() => IsPrivate || IsCanceled ? null : ParseLocationLink(Location) ?? ParseHttpLink(ConferenceUrl);

    internal static Uri? ParseLocationLink(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        const string conferenceLabel = "ВКС";
        string location = value.Trim();
        if (location.Length > conferenceLabel.Length &&
            location.StartsWith(conferenceLabel, StringComparison.OrdinalIgnoreCase) &&
            (location[conferenceLabel.Length] == ':' || char.IsWhiteSpace(location[conferenceLabel.Length])))
        {
            location = location[conferenceLabel.Length..].TrimStart();
            if (location.StartsWith(':'))
                location = location[1..].TrimStart();
        }

        return ParseHttpLink(location);
    }

    internal static Uri? ParseHttpLink(string? text)
    {
        if (string.IsNullOrEmpty(text) ||
            text.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) || character == '\\') ||
            !Uri.TryCreate(text, UriKind.Absolute, out var address) ||
            !address.IsWellFormedOriginalString() ||
            (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp) ||
            address.Host.Length == 0 || address.UserInfo.Length != 0)
        {
            return null;
        }

        try
        {
            // Validate the host in the same form that the meeting menu displays.
            _ = address.IdnHost;
            return address;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    // Appointment equality is used to reuse calendar cards across worker refreshes.
    private sealed class AttendeeList(IList<string> names) : ReadOnlyCollection<string>(names), IEquatable<AttendeeList>
    {
        internal static readonly AttendeeList EmptyAttendees = new(Array.Empty<string>());

        public bool Equals(AttendeeList? other) => ReferenceEquals(this, other) ||
            other is not null && this.SequenceEqual(other, StringComparer.Ordinal);

        public override bool Equals(object? obj) => obj is AttendeeList other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var name in this)
                hash.Add(name, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }
}

public sealed record CalendarReadResult(IReadOnlyList<CalendarAppointment> Appointments, int SkippedItems);
