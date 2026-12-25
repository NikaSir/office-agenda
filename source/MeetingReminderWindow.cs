using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace OutlookAgenda;

internal sealed class MeetingReminderWindow : Window
{
    private const double MarginFromEdge = 16;
    private const double CardWidth = 370;
    private const double CardGap = 8;
    private const uint MoveWithoutActivation = 0x0001 | 0x0004 | 0x0010; // NOSIZE | NOZORDER | NOACTIVATE

    private readonly Action<Uri> _openLink;
    internal Func<Uri, string>? ConferenceLabel { get; init; }
    private readonly List<MeetingReminderCard> _cards = [];
    private readonly StackPanel _cardStack = new();
    private readonly ScrollViewer _viewport;
    private string? _monitorDeviceName;
    private AgendaReminderCorner _corner = AgendaReminderCorner.BottomRight;
    private bool _placeQueued;

    internal MeetingReminderWindow(Action<Uri> openLink)
    {
        _openLink = openLink;
        Title = "Напоминания о встречах";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // The primary monitor contains virtual-screen origin. Size the HWND there at its actual DPI.
        Left = 0;
        Top = 0;
        Opacity = 0;

        _viewport = new ScrollViewer
        {
            Content = _cardStack,
            Width = CardWidth,
            MaxHeight = Math.Max(1, SystemParameters.WorkArea.Height - 2 * MarginFromEdge),
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Content = _viewport;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _cards.Count == 0)
                return;
            e.Handled = true;
            Dismiss(_cards.FirstOrDefault(card => card.IsKeyboardFocusWithin) ?? _cards[^1]);
        };
        SizeChanged += (_, _) => QueuePlacement();
        DpiChanged += (_, _) => QueuePlacement();
    }

    private bool IsTopCorner => _corner is AgendaReminderCorner.TopLeft or AgendaReminderCorner.TopRight;

    internal IReadOnlyList<MeetingReminderCard> Cards => _cards;

    internal MeetingReminderCard AddReminder(CalendarAppointment appointment, DateTime nowUtc, bool dark, bool highContrast)
    {
        var card = new MeetingReminderCard(appointment, dark, highContrast, _openLink) { ConferenceLabel = ConferenceLabel };
        card.RefreshConferenceLabel();
        card.DismissRequested += (_, _) => Dismiss(card);
        card.UpdateCountdown(nowUtc);
        _cards.Add(card);
        _cardStack.Children.Insert(IsTopCorner ? 0 : _cardStack.Children.Count, card);
        SetCardSpacing();

        if (IsVisible)
        {
            PlaceOnMonitor();
            RevealLatest();
            card.Announce();
        }
        return card;
    }

    internal void Dismiss(MeetingReminderCard card)
    {
        if (!_cards.Remove(card))
            return;

        int visualIndex = _cardStack.Children.IndexOf(card);
        bool hasFocus = card.IsKeyboardFocusWithin;
        _cardStack.Children.RemoveAt(visualIndex);
        if (_cards.Count == 0)
        {
            Close();
            return;
        }

        SetCardSpacing();
        PlaceOnMonitor();
        if (hasFocus)
            ((MeetingReminderCard)_cardStack.Children[Math.Min(visualIndex, _cards.Count - 1)]).FocusDismiss();
    }

    private void SetCardSpacing()
    {
        for (int i = 0; i < _cardStack.Children.Count; i++)
            ((MeetingReminderCard)_cardStack.Children[i]).Margin = new Thickness(0, i == 0 ? 0 : CardGap, 0, 0);
    }

    private void RevealLatest()
    {
        if (IsTopCorner)
            _viewport.ScrollToTop();
        else
            _viewport.ScrollToBottom();
    }

    internal void SetPlacement(string? monitorDeviceName, AgendaReminderCorner corner)
    {
        if (string.Equals(_monitorDeviceName, monitorDeviceName, StringComparison.OrdinalIgnoreCase) && _corner == corner)
            return;

        bool wasTopCorner = IsTopCorner;
        _monitorDeviceName = monitorDeviceName;
        _corner = corner;
        bool orderChanged = wasTopCorner != IsTopCorner;
        if (orderChanged)
        {
            _cardStack.Children.Clear();
            foreach (var card in IsTopCorner ? Enumerable.Reverse(_cards) : _cards)
                _cardStack.Children.Add(card);
            SetCardSpacing();
        }

        PlaceOnMonitor();
        if (orderChanged && IsVisible)
            RevealLatest();
    }

    internal void ShowPassively()
    {
        Show();
        PlaceOnMonitor();
        RevealLatest();
        Opacity = 1;
        if (_cards.Count > 0)
            _cards[^1].Announce();
    }

    internal void PlaceOnMonitor()
    {
        if (!IsVisible || EdgeDockController.ReminderWorkArea(_monitorDeviceName) is not { } work)
            return;

        nint handle = new WindowInteropHelper(this).Handle;
        uint dpi = GetDpiForWindow(handle);
        double scale = dpi > 0 ? dpi / 96d : 1;
        int margin = (int)Math.Round(MarginFromEdge * scale);
        _viewport.Width = Math.Max(1, Math.Min(CardWidth, (work.Width - 2 * margin) / scale));
        _viewport.MaxHeight = Math.Max(1, (work.Height - 2 * margin) / scale);
        UpdateLayout();

        if (!GetWindowRect(handle, out var current))
            return;

        int width = current.Right - current.Left;
        int height = current.Bottom - current.Top;
        bool atLeft = _corner is AgendaReminderCorner.TopLeft or AgendaReminderCorner.BottomLeft;
        int left = CornerCoordinate(work.Left, work.Right, width, margin, atLeft);
        int top = CornerCoordinate(work.Top, work.Bottom, height, margin, IsTopCorner);
        if (current.Left != left || current.Top != top)
            SetWindowPos(handle, 0, left, top, 0, 0, MoveWithoutActivation);

        static int CornerCoordinate(int start, int end, int length, int margin, bool atStart)
        {
            int largest = Math.Max(start, end - length);
            return Math.Clamp(atStart ? start + margin : largest - margin, start, largest);
        }
    }

    private void QueuePlacement()
    {
        if (_placeQueued)
            return;
        _placeQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _placeQueued = false;
            PlaceOnMonitor();
        }, DispatcherPriority.Render);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        internal int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out WindowRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
