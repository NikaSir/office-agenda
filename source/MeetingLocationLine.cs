using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace OutlookAgenda;

internal sealed class MeetingLocationLine : TextBlock
{
    private readonly Action<Uri> _openLink;
    private Hyperlink? _link;
    private bool _primaryAction;
    private Uri? _address;

    internal MeetingLocationLine(Action<Uri> openLink)
    {
        _openLink = openLink;
        FontSize = 11;
        TextTrimming = TextTrimming.CharacterEllipsis;
    }

    internal void SetLocation(string location, Uri? address, string? label = null)
    {
        _link = null;
        _address = address;
        _primaryAction = false;
        Inlines.Clear();
        Visibility = address is null && string.IsNullOrWhiteSpace(location) ? Visibility.Collapsed : Visibility.Visible;
        if (address is null)
        {
            Text = location;
            return;
        }

        _link = new Hyperlink(new Run("Открыть ВКС")) { Focusable = true, ToolTip = address.AbsoluteUri };
        _link.Click += (_, e) =>
        {
            e.Handled = true;
            _openLink(address);
        };
        Inlines.Add(_link);
        UpdateConferenceLabel(label ?? "Открыть ВКС");
    }

    internal void UpdateConferenceLabel(string label)
    {
        if (_link is null || _address is null) return;
        if (_link.Inlines.FirstInline is Run run) run.Text = label;
        _link.ToolTip = label == "Открыть ВКС" ? _address.AbsoluteUri : $"{label}\n{_address.AbsoluteUri}";
        System.Windows.Automation.AutomationProperties.SetName(_link, label);
    }

    internal bool IsLinkInput(object source) =>
        _link is not null && (ReferenceEquals(source, _link) ||
            source is Run run && ReferenceEquals(run.Parent, _link));

    internal void UpdateForeground(Brush textBrush, Brush linkBrush, bool primaryAction = false)
    {
        Foreground = textBrush;
        if (_link is null)
            return;

        _link.Foreground = primaryAction ? AgendaNikaSColors.Ink : linkBrush;
        if (_primaryAction == primaryAction)
            return;

        _primaryAction = primaryAction;
        if (primaryAction)
        {
            _link.Background = AgendaNikaSColors.Action;
            _link.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            _link.ClearValue(TextElement.BackgroundProperty);
            _link.ClearValue(TextElement.FontWeightProperty);
        }
    }
}
