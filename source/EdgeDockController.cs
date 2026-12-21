using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace OutlookAgenda;

public enum DockSide { Left, Right }
public enum DockMode { Pinned, AutoHide }
internal sealed record AgendaMonitor(string DeviceName, string Label);

public sealed class EdgeDockController : IDisposable
{
    private const double HorizontalInset = 8;
    private const double VerticalInset = 12;
    private const double EdgeWidth = 22;
    private const double EdgeHeight = 86;
    private const double SlideDuration = 150;

    private readonly Window _window;
    private readonly TranslateTransform _slideOffset = new();
    private readonly double _configuredMaxWidth;
    private readonly double _configuredMaxHeight;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _hoverTimer;
    private readonly DispatcherTimer _slideTimer;
    private readonly Stopwatch _slideElapsed = new();
    private DockSide _side = DockSide.Right;
    private DockMode _mode = DockMode.Pinned;
    private IntPtr _monitor;
    private HwndSource? _mainSource;
    private HwndSource? _edgeSource;
    private Window? _edgeWindow;
    private TextBlock? _edgeChevron;
    private Button? _edgeButton;
    private bool _dark;
    private bool _highContrast;
    private bool _suspended;
    private bool _meetingMenuOpen;
    private bool _holdOpenWhileActive;
    private bool _resolvePreferredMonitor;
    private bool _positionQueued;
    private bool _disposed;
    private double _slideProgress = 1;
    private PanelMove? _panelMove;

    internal string? SelectedMonitor { get; private set; }
    internal event EventHandler? SystemSettingsChanged;

    public EdgeDockController(Window window, FrameworkElement panelSurface)
    {
        _window = window;
        panelSurface.RenderTransform = _slideOffset;
        _configuredMaxWidth = window.MaxWidth;
        _configuredMaxHeight = window.MaxHeight;
        _hideTimer = MakeTimer(TimeSpan.FromMilliseconds(680), HideAfterDelay);
        _hoverTimer = MakeTimer(TimeSpan.FromMilliseconds(130), RevealAfterHover);
        _slideTimer = MakeTimer(TimeSpan.FromMilliseconds(16), AdvanceSlide);

        _window.Topmost = true;
        if (!_window.IsVisible)
            _window.ShowActivated = false;
        _window.WindowStartupLocation = WindowStartupLocation.Manual;
        _window.SourceInitialized += MainSourceInitialized;
        _window.SizeChanged += MainSizeChanged;
        _window.IsVisibleChanged += MainVisibilityChanged;
        _window.MouseEnter += MainMouseEnter;
        _window.MouseLeave += MainMouseLeave;
        _window.Deactivated += MainDeactivated;
        _window.Closed += MainClosed;

        IntPtr handle = new WindowInteropHelper(_window).Handle;
        _monitor = handle == IntPtr.Zero
            ? MonitorAtPointer()
            : Native.MonitorFromWindow(handle, Native.MonitorDefaultToNearest);
        if (handle != IntPtr.Zero)
            AttachMainSource(handle);
    }

    public void Apply(DockSide side, DockMode mode)
    {
        if (_disposed || (_mode == mode && _side == side))
            return;

        _side = side;
        _mode = mode;
        StopSlide();
        _hoverTimer.Stop();
        _hideTimer.Stop();
        UpdateChevron();

        if (_mode == DockMode.Pinned)
        {
            if (_mainSource is not null && !_window.IsVisible)
                ShowMain(activate: false, slide: false);
            else
                _edgeWindow?.Hide();
        }
        else if (_window.IsVisible)
        {
            ScheduleHide();
        }
        else if (_mainSource is not null)
        {
            ShowEdge();
        }

        QueuePosition();
    }

    internal void ApplyAppearance(bool dark, bool highContrast)
    {
        _dark = dark;
        _highContrast = highContrast;
        ApplyEdgeColors();
    }

    public void Reveal()
    {
        if (_disposed)
            return;

        _holdOpenWhileActive = true;
        ShowMain(activate: true, slide: _mode == DockMode.AutoHide);
    }

    internal IReadOnlyList<AgendaMonitor> GetMonitors()
    {
        var result = new List<AgendaMonitor>();
        foreach (var monitor in ReadMonitors())
        {
            string name = monitor.Info.DeviceName;
            const string displayPrefix = @"\\.\DISPLAY";
            if (name.StartsWith(displayPrefix, StringComparison.OrdinalIgnoreCase))
                name = $"Экран {name[displayPrefix.Length..]}";
            string dimensions = $"{monitor.Info.MonitorArea.Width} × {monitor.Info.MonitorArea.Height}";
            bool primary = (monitor.Info.Flags & Native.PrimaryMonitor) != 0;
            string label = primary ? $"{name} ({dimensions}, основной)" : $"{name} ({dimensions})";
            result.Add(new AgendaMonitor(monitor.DeviceName, label));
        }

        return result;
    }

    internal void SelectMonitor(string? deviceName)
    {
        if (_disposed)
            return;

        SelectedMonitor = string.IsNullOrWhiteSpace(deviceName) ? null : deviceName;
        _resolvePreferredMonitor = SelectedMonitor is not null;
        if (SelectedMonitor is null)
            _monitor = MonitorAtPointer();
        QueuePosition();
    }

    internal bool BeginMove()
    {
        if (_disposed || _panelMove is not null || !_window.IsVisible ||
            _mainSource is not { IsDisposed: false } ||
            !Native.GetCursorPos(out Native.Point pointer))
            return false;

        _panelMove = new PanelMove(pointer, pointer);
        StopSlide();
        _hideTimer.Stop();
        _hoverTimer.Stop();
        return true;
    }

    internal void MoveToPointer()
    {
        if (_panelMove is not { } movement || _mainSource is not { IsDisposed: false } source ||
            !Native.GetCursorPos(out Native.Point pointer) ||
            !Native.GetWindowRect(source.Handle, out Native.Rect bounds))
            return;

        // Continue from the current native rectangle so WPF can scale the window between monitors.
        _panelMove = movement with { Previous = pointer };
        Move(source.Handle, bounds, bounds.Left + (pointer.X - movement.Previous.X),
            bounds.Top + (pointer.Y - movement.Previous.Y));
    }

    internal (DockSide Side, string DeviceName)? EndMove(bool canceled)
    {
        if (_panelMove is not { } movement)
            return null;

        _panelMove = null;
        (DockSide Side, string DeviceName)? placement = null;
        if (!canceled && Native.GetCursorPos(out Native.Point pointer) &&
            (pointer.X != movement.Start.X || pointer.Y != movement.Start.Y))
        {
            IntPtr targetMonitor = Native.MonitorFromPoint(pointer, Native.MonitorDefaultToNearest);
            if (TryReadMonitor(targetMonitor, out Native.MonitorInfo monitorInfo))
            {
                var middle = ((long)monitorInfo.WorkArea.Left + monitorInfo.WorkArea.Right) / 2.0;
                var targetSide = pointer.X < middle ? DockSide.Left : pointer.X > middle ? DockSide.Right : _side;
                if (_monitor != targetMonitor || _side != targetSide)
                {
                    var deviceName = ReadMonitorKey(monitorInfo.DeviceName);
                    SelectedMonitor = deviceName;
                    _monitor = targetMonitor;
                    _side = targetSide;
                    _resolvePreferredMonitor = false;
                    UpdateChevron();
                    placement = (targetSide, deviceName);
                }
            }
        }

        PositionWindows();
        ScheduleHide();
        return placement;
    }

    public void SuspendAutoHide(bool suspended)
    {
        if (_disposed || _suspended == suspended)
            return;

        _suspended = suspended;
        if (suspended)
        {
            _hideTimer.Stop();
            return;
        }

        ScheduleHide();
    }

    internal void SetMeetingMenuOpen(bool isOpen)
    {
        _meetingMenuOpen = isOpen;
        if (isOpen)
            _hideTimer.Stop();
        else
            ScheduleHide();
    }

    private DispatcherTimer MakeTimer(TimeSpan interval, EventHandler tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input, _window.Dispatcher)
        {
            Interval = interval
        };
        timer.Tick += tick;
        return timer;
    }

    private void MainSourceInitialized(object? sender, EventArgs e)
    {
        AttachMainSource(new WindowInteropHelper(_window).Handle);
    }

    private void AttachMainSource(IntPtr handle)
    {
        _mainSource = HwndSource.FromHwnd(handle);
        _mainSource?.AddHook(WindowMessage);
        PositionWindows();
    }

    private void MainSizeChanged(object sender, SizeChangedEventArgs e) => QueuePosition();

    private void MainVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_window.IsVisible)
            return;

        QueuePosition();
        ScheduleHide();
    }

    private void MainMouseEnter(object sender, MouseEventArgs e) => _hideTimer.Stop();

    private void MainMouseLeave(object sender, MouseEventArgs e) => ScheduleHide();

    private void MainDeactivated(object? sender, EventArgs e)
    {
        if (!_holdOpenWhileActive)
            return;

        _holdOpenWhileActive = false;
        ScheduleHide();
    }

    private void MainClosed(object? sender, EventArgs e) => Dispose();

    private void ShowMain(bool activate, bool slide)
    {
        _hideTimer.Stop();
        _hoverTimer.Stop();
        if (activate && _window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        if (!_window.IsVisible)
        {
            _slideProgress = slide && SystemParameters.ClientAreaAnimation ? 0 : 1;
            _window.ShowActivated = activate;
            OffsetPanel();
            PositionWindows();
            _window.Show();
            if (_slideProgress < 1)
            {
                _slideElapsed.Restart();
                _slideTimer.Start();
            }
        }

        if (activate && !_window.IsActive)
            _window.Activate();
        _edgeWindow?.Hide();
        ScheduleHide();
    }

    private void ScheduleHide()
    {
        if (_mode != DockMode.AutoHide || _suspended || _meetingMenuOpen || _panelMove is not null || !_window.IsVisible)
            return;

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void HideAfterDelay(object? sender, EventArgs e)
    {
        _hideTimer.Stop();
        if (_mode != DockMode.AutoHide || _suspended || _meetingMenuOpen || _panelMove is not null || !_window.IsVisible)
            return;

        if (_window.IsMouseOver || (_holdOpenWhileActive && _window.IsActive))
            return;

        if (PointerAtEdge())
        {
            _hideTimer.Start();
            return;
        }

        StopSlide();
        _holdOpenWhileActive = false;
        _window.Hide();
        ShowEdge();
    }

    private void ShowEdge()
    {
        _edgeWindow ??= CreateEdgeWindow();
        PositionWindows();
        _edgeWindow.Show();
        QueuePosition();
    }

    private Window CreateEdgeWindow()
    {
        var chevron = new TextBlock
        {
            FontSize = 23,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _edgeChevron = chevron;
        UpdateChevron();

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);

        var button = new Button
        {
            Content = chevron,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = border },
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = "Открыть расписание Outlook"
        };
        _edgeButton = button;
        ApplyEdgeColors();
        AutomationProperties.SetName(button, "Открыть расписание Outlook");
        button.Click += (_, _) => Reveal();

        var window = new Window
        {
            Title = "Расписание Outlook",
            Icon = _window.Icon,
            Width = EdgeWidth,
            Height = EdgeHeight,
            WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowActivated = false,
            ShowInTaskbar = false,
            Topmost = true,
            Content = button
        };
        window.MouseEnter += (_, _) => _hoverTimer.Start();
        window.MouseLeave += (_, _) => _hoverTimer.Stop();
        window.Closing += EdgeClosing;
        window.Closed += (_, _) =>
        {
            _edgeWindow = null;
            _edgeSource = null;
            _edgeChevron = null;
            _edgeButton = null;
        };

        var handle = new WindowInteropHelper(window).EnsureHandle();
        _edgeSource = HwndSource.FromHwnd(handle);
        _edgeSource?.AddHook(WindowMessage);
        return window;
    }

    private void EdgeClosing(object? sender, CancelEventArgs e)
    {
        if (_disposed)
            return;

        e.Cancel = true;
        _window.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_disposed)
                _window.Close();
        }));
    }

    private static readonly Brush LightEdgeBackground = AgendaDayView.Color(0xFFF1F6FB);
    private static readonly Brush LightEdgeBorder = AgendaDayView.Color(0xFF7B9EBA);
    private static readonly Brush LightEdgeInk = AgendaDayView.Color(0xFF255275);

    private void ApplyEdgeColors()
    {
        if (_edgeButton is null || _edgeChevron is null)
            return;

        _edgeButton.Background = _highContrast ? SystemColors.WindowBrush
            : _dark ? AgendaCalendarDarkPalette.Surface : LightEdgeBackground;
        _edgeButton.BorderBrush = _highContrast ? SystemColors.WindowTextBrush
            : _dark ? AgendaCalendarDarkPalette.Border : LightEdgeBorder;
        _edgeChevron.Foreground = _highContrast ? SystemColors.WindowTextBrush
            : _dark ? AgendaCalendarDarkPalette.Ink : LightEdgeInk;
    }

    private void UpdateChevron()
    {
        if (_edgeChevron is not null)
            _edgeChevron.Text = _side == DockSide.Left ? "›" : "‹";
    }

    private void RevealAfterHover(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (_mode == DockMode.AutoHide && _edgeWindow is { IsVisible: true, IsMouseOver: true })
            ShowMain(activate: false, slide: true);
    }

    private void AdvanceSlide(object? sender, EventArgs e)
    {
        double progress = Math.Min(1, _slideElapsed.Elapsed.TotalMilliseconds / SlideDuration);
        _slideProgress = 1 - (1 - progress) * (1 - progress);
        OffsetPanel();
        if (progress >= 1)
            StopSlide();
    }

    private void OffsetPanel()
    {
        double width = _window.ActualWidth > 0 ? _window.ActualWidth : _window.Width;
        double direction = _side == DockSide.Left ? -1 : 1;
        _slideOffset.X = direction * width * (1 - _slideProgress);
    }

    private void StopSlide()
    {
        _slideElapsed.Stop();
        _slideTimer.Stop();
        _slideProgress = 1;
        _slideOffset.X = 0;
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Opening by hover keeps focus in the current app. A click activates the main panel.
        if (message == Native.WmMouseActivate && hwnd == _edgeSource?.Handle)
        {
            handled = true;
            return new IntPtr(Native.MaNoActivate);
        }

        bool displaysMayHaveChanged = message is Native.WmDisplayChange or Native.WmDeviceChange or Native.WmSettingChange;
        if (displaysMayHaveChanged)
            _resolvePreferredMonitor = SelectedMonitor is not null;

        if (displaysMayHaveChanged || message == Native.WmDpiChanged)
            QueuePosition();
        if (hwnd == _mainSource?.Handle && (displaysMayHaveChanged ||
            message is Native.WmTimeChange or Native.WmThemeChanged or Native.WmSysColorChange))
            SystemSettingsChanged?.Invoke(this, EventArgs.Empty);
        return IntPtr.Zero;
    }

    private void QueuePosition()
    {
        if (_disposed || _panelMove is not null || _positionQueued || _window.Dispatcher.HasShutdownStarted)
            return;

        _positionQueued = true;
        _window.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            _positionQueued = false;
            PositionWindows();
        }));
    }

    private void PositionWindows()
    {
        if (_disposed || _panelMove is not null || _mainSource is null || !TryGetWorkArea(out Native.Rect workArea))
            return;

        IntPtr mainHandle = _mainSource.Handle;
        double scale = GetScale(mainHandle);
        double maxWidth = Math.Min(_configuredMaxWidth, workArea.Width / scale - 2 * HorizontalInset);
        double maxHeight = Math.Min(_configuredMaxHeight, workArea.Height / scale - 2 * VerticalInset);
        _window.SetCurrentValue(FrameworkElement.MaxWidthProperty, Math.Max(_window.MinWidth, maxWidth));
        _window.SetCurrentValue(FrameworkElement.MaxHeightProperty, Math.Max(_window.MinHeight, maxHeight));
        int mainTop = workArea.Top + Pixels(VerticalInset, scale);
        int mainHeight = Math.Min(workArea.Height, Pixels(Math.Min(_window.ActualHeight, _window.MaxHeight), scale));

        if (Native.GetWindowRect(mainHandle, out Native.Rect mainBounds))
        {
            int margin = Pixels(HorizontalInset, scale);
            int width = Pixels(Math.Min(_window.ActualWidth, _window.MaxWidth), scale);
            if (width <= 0)
                width = Pixels(Math.Min(_window.Width, _window.MaxWidth), scale);
            if (width <= 0)
                width = mainBounds.Width;

            int left = _side == DockSide.Left
                ? workArea.Left + margin
                : workArea.Right - margin - width;
            Move(mainHandle, mainBounds, left, mainTop);
        }

        if (_edgeSource is null)
            return;

        IntPtr edgeHandle = _edgeSource.Handle;
        double edgeScale = GetScale(edgeHandle);
        if (Native.GetWindowRect(edgeHandle, out Native.Rect edgeBounds))
        {
            int left = _side == DockSide.Left ? workArea.Left : workArea.Right - Pixels(EdgeWidth, edgeScale);
            int height = Pixels(EdgeHeight, edgeScale);
            int top = Math.Clamp(mainTop + (mainHeight - height) / 2, workArea.Top,
                Math.Max(workArea.Top, workArea.Bottom - height));
            Move(edgeHandle, edgeBounds, left, top);
        }
    }

    private bool TryGetWorkArea(out Native.Rect workArea)
    {
        bool found = TryReadMonitor(_monitor, out Native.MonitorInfo info);
        if (SelectedMonitor is { } requested && (_resolvePreferredMonitor || !found))
        {
            _resolvePreferredMonitor = false;
            var preferred = ReadMonitors().Find(monitor => MatchesDevice(monitor, requested));
            if (preferred is not null)
            {
                _monitor = preferred.Handle;
                workArea = preferred.Info.WorkArea;
                return true;
            }

            found = false;
        }

        if (!found)
        {
            _monitor = MonitorAtPointer();
            found = TryReadMonitor(_monitor, out info);
        }
        workArea = info.WorkArea;
        return found;
    }

    internal static System.Drawing.Rectangle? ReminderWorkArea(string? deviceName)
    {
        if (deviceName is not null &&
            ReadMonitors().Find(monitor => MatchesDevice(monitor, deviceName)) is { } requested)
        {
            return ToRectangle(requested.Info.WorkArea);
        }

        var primary = Native.MonitorFromPoint(default, Native.MonitorDefaultToPrimary);
        return TryReadMonitor(primary, out var info) ? ToRectangle(info.WorkArea) : null;

        static System.Drawing.Rectangle ToRectangle(Native.Rect rect) =>
            System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    private static bool MatchesDevice(DisplayMonitor monitor, string requested) =>
        string.Equals(monitor.DeviceName, requested, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(monitor.Info.DeviceName, requested, StringComparison.OrdinalIgnoreCase);

    private static bool TryReadMonitor(IntPtr handle, out Native.MonitorInfo info)
    {
        info = new Native.MonitorInfo
        {
            Size = Marshal.SizeOf<Native.MonitorInfo>(),
            DeviceName = string.Empty
        };
        return handle != IntPtr.Zero && Native.GetMonitorInfo(handle, ref info) &&
            info.WorkArea.Width > 0 && info.WorkArea.Height > 0;
    }

    private static List<DisplayMonitor> ReadMonitors()
    {
        var monitors = new List<DisplayMonitor>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            if (TryReadMonitor(handle, out Native.MonitorInfo info))
                monitors.Add(new DisplayMonitor(handle, info, ReadMonitorKey(info.DeviceName)));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    private static string ReadMonitorKey(string displayName)
    {
        var monitor = new Native.DisplayDevice
        {
            Size = Marshal.SizeOf<Native.DisplayDevice>(),
            Name = string.Empty,
            Description = string.Empty,
            DeviceId = string.Empty,
            DeviceKey = string.Empty
        };
        if (Native.EnumDisplayDevices(displayName, 0, ref monitor, Native.GetDeviceInterfaceName) &&
            !string.IsNullOrEmpty(monitor.DeviceId))
            return monitor.DeviceId;

        return displayName;
    }

    private sealed record DisplayMonitor(IntPtr Handle, Native.MonitorInfo Info, string DeviceName);
    private readonly record struct PanelMove(Native.Point Start, Native.Point Previous);

    private bool PointerAtEdge()
    {
        if (_edgeSource is null || !Native.GetCursorPos(out Native.Point point) ||
            !Native.GetWindowRect(_edgeSource.Handle, out Native.Rect bounds))
            return false;

        return point.X >= bounds.Left && point.X < bounds.Right &&
               point.Y >= bounds.Top && point.Y < bounds.Bottom;
    }

    private static IntPtr MonitorAtPointer() =>
        Native.GetCursorPos(out Native.Point point)
            ? Native.MonitorFromPoint(point, Native.MonitorDefaultToNearest)
            : Native.MonitorFromPoint(default, Native.MonitorDefaultToNearest);

    private static double GetScale(IntPtr handle)
    {
        uint dpi = Native.GetDpiForWindow(handle);
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    private static int Pixels(double size, double scale) =>
        double.IsFinite(size) ? (int)Math.Round(size * scale) : 0;

    private static void Move(IntPtr handle, Native.Rect current, int x, int y)
    {
        if (current.Left == x && current.Top == y)
            return;

        Native.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0,
            Native.SwpNoSize | Native.SwpNoZOrder | Native.SwpNoActivate);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _panelMove = null;
        _hideTimer.Stop();
        _hoverTimer.Stop();
        StopSlide();
        _window.SourceInitialized -= MainSourceInitialized;
        _window.SizeChanged -= MainSizeChanged;
        _window.IsVisibleChanged -= MainVisibilityChanged;
        _window.MouseEnter -= MainMouseEnter;
        _window.MouseLeave -= MainMouseLeave;
        _window.Deactivated -= MainDeactivated;
        _window.Closed -= MainClosed;
        if (_mainSource is { IsDisposed: false })
            _mainSource.RemoveHook(WindowMessage);
        if (_edgeSource is { IsDisposed: false })
            _edgeSource.RemoveHook(WindowMessage);
        _edgeWindow?.Close();
    }

    private static class Native
    {
        internal const uint MonitorDefaultToPrimary = 1;
        internal const uint MonitorDefaultToNearest = 2;
        internal const uint GetDeviceInterfaceName = 1;
        internal const uint PrimaryMonitor = 1;
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpNoZOrder = 0x0004;
        internal const uint SwpNoActivate = 0x0010;
        internal const int WmSettingChange = 0x001A;
        internal const int WmThemeChanged = 0x031A;
        internal const int WmSysColorChange = 0x0015;
        internal const int WmTimeChange = 0x001E;
        internal const int WmMouseActivate = 0x0021;
        internal const int WmDisplayChange = 0x007E;
        internal const int WmDeviceChange = 0x0219;
        internal const int WmDpiChanged = 0x02E0;
        internal const int MaNoActivate = 3;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            internal int X;
            internal int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;
            internal readonly int Width => Right - Left;
            internal readonly int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct MonitorInfo
        {
            internal int Size;
            internal Rect MonitorArea;
            internal Rect WorkArea;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            internal string DeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DisplayDevice
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string Description;
            internal uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string DeviceId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string DeviceKey;
        }

        [return: MarshalAs(UnmanagedType.Bool)]
        internal delegate bool MonitorEnumerator(IntPtr monitor, IntPtr hdc, IntPtr monitorRect, IntPtr data);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayDevices(string displayName, uint deviceNumber,
            ref DisplayDevice device, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clipRect, MonitorEnumerator callback, IntPtr data);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr window, out Rect bounds);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out Point point);

        [DllImport("user32.dll")]
        internal static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
