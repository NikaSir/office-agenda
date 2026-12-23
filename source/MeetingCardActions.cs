using System.Windows;
using System.Windows.Controls;

namespace OutlookAgenda;

internal sealed record MeetingCardActions(
    Func<CalendarAppointment, Task> Open,
    Func<CalendarAppointment, Task> OpenSeries,
    Action<Uri> OpenLink,
    Action<bool> SetMenuOpen)
{
    internal bool Dark { get; init; }
    internal Action<Uri>? OpenBrowser { get; init; }
    internal Func<Uri, bool>? HasNativeTarget { get; init; }

    internal ContextMenu CreateMenu(CalendarAppointment appointment, Uri? link)
    {
        var open = new MenuItem { Header = "Открыть" };
        open.Click += async (_, e) =>
        {
            e.Handled = true;
            await Open(appointment);
        };
        var series = new MenuItem { Header = "Открыть ряд", IsEnabled = appointment.IsRecurring };
        series.Click += async (_, e) =>
        {
            e.Handled = true;
            await OpenSeries(appointment);
        };
        var video = new MenuItem
        {
            Header = link is null ? "Открыть ВКС" : $"Открыть ВКС ({link.IdnHost})",
            IsEnabled = link is not null,
            ToolTip = link?.AbsoluteUri
        };
        video.Click += (_, e) =>
        {
            e.Handled = true;
            if (link is not null)
                OpenLink(link);
        };

        var menu = new ContextMenu { Items = { open, series, video } };
        if (link is not null && OpenBrowser is not null && HasNativeTarget?.Invoke(link) == true)
        {
            var browser = new MenuItem { Header = "Открыть ВКС в браузере" };
            browser.Click += (_, e) => { e.Handled = true; OpenBrowser(link); };
            menu.Items.Add(browser);
        }
        if (Dark)
            ApplyDarkMenuColors(menu);
        menu.Opened += (_, _) => SetMenuOpen(true);
        menu.Closed += (_, _) => SetMenuOpen(false);
        return menu;
    }

    private static void ApplyDarkMenuColors(ContextMenu menu)
    {
        menu.Background = AgendaCalendarDarkPalette.Surface;
        menu.BorderBrush = AgendaCalendarDarkPalette.Border;
        var items = new Style(typeof(MenuItem));
        items.Setters.Add(new Setter(Control.ForegroundProperty, AgendaCalendarDarkPalette.Ink));
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Control.ForegroundProperty, AgendaCalendarDarkPalette.Secondary));
        items.Triggers.Add(disabled);
        foreach (MenuItem item in menu.Items)
            item.Style = items;
    }
}
