using System.Drawing;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private const int MinimumSettingsWidth = 470;
    private const int MinimumSettingsHeight = 340;
    private const int SettingsResizeBorder = 6;
    private const int SettingsResizeGripSize = 18;
    private const int WmNcHitTest = 0x0084;
    private const int WmDpiChanged = 0x02E0;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const int HitTransparent = -1;
    private const int HitLeft = 10;
    private const int HitRight = 11;
    private const int HitTop = 12;
    private const int HitTopLeft = 13;
    private const int HitTopRight = 14;
    private const int HitBottom = 15;
    private const int HitBottomLeft = 16;
    private const int HitBottomRight = 17;

    private readonly SettingsSizingGrip _settingsResizeGrip = new()
    {
        Name = "SettingsResizeGrip",
        AccessibleName = "Изменить размер окна",
        Anchor = Forms.AnchorStyles.Bottom | Forms.AnchorStyles.Right,
        Margin = new Forms.Padding(5, 0, 0, 0),
        Size = new Size(SettingsResizeGripSize, SettingsResizeGripSize),
        TabStop = false
    };
    private Size _lastSettingsOuterSize;
    private AgendaWindowLocation? _settingsLocation;
    private bool _settingsGeometryReady;
    private bool _ignoreSettingsSizeChanges;
    private bool _settingsInSizeMove;
    private int SettingsWidth { get; set; }
    private int SettingsHeight { get; set; }

    private void InitializeSettingsGeometry(AgendaPreferences preferences)
    {
        SettingsWidth = preferences.SettingsWidth;
        SettingsHeight = preferences.SettingsHeight;
        _settingsLocation = preferences.SettingsLocation;
        if (_settingsLocation is { } location && Forms.Screen.AllScreens.FirstOrDefault(screen =>
            StringComparer.OrdinalIgnoreCase.Equals(screen.DeviceName, location.MonitorDeviceName)) is { } monitor)
        {
            // Create the handle on the saved monitor to get its DPI before restoring logical bounds.
            StartPosition = Forms.FormStartPosition.Manual;
            Location = monitor.WorkingArea.Location;
        }
        SizeGripStyle = Forms.SizeGripStyle.Hide;
        foreach (Forms.Control child in Controls)
            BindResizeTarget(child);
    }

    internal bool RememberWindowGeometry(AgendaPreferences preferences)
    {
        if (!_settingsGeometryReady || (preferences.SettingsWidth, preferences.SettingsHeight, preferences.SettingsLocation) ==
            (SettingsWidth, SettingsHeight, _settingsLocation))
            return false;

        preferences.SettingsWidth = SettingsWidth;
        preferences.SettingsHeight = SettingsHeight;
        preferences.SettingsLocation = _settingsLocation;
        return true;
    }

    protected override void OnFormClosing(Forms.FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || !_settingsGeometryReady || WindowState != Forms.FormWindowState.Normal)
            return;

        var monitor = Forms.Screen.FromControl(this);
        var area = monitor.WorkingArea;
        _settingsLocation = new AgendaWindowLocation(monitor.DeviceName,
            ToLogicalUnits(Math.Max(0, Left - area.Left)), ToLogicalUnits(Math.Max(0, Top - area.Top)));
    }

    private int ToLogicalUnits(int devicePixels) => (int)Math.Round(devicePixels * 96d / DeviceDpi);

    private void RefreshSettingsGeometry()
    {
        if (!IsHandleCreated || IsDisposed || _settingsInSizeMove)
            return;

        var monitor = Forms.Screen.FromControl(this);
        Rectangle area = monitor.WorkingArea;
        int left = Left;
        int top = Top;
        if (!_settingsGeometryReady && _settingsLocation is { } saved &&
            StringComparer.OrdinalIgnoreCase.Equals(saved.MonitorDeviceName, monitor.DeviceName))
        {
            left = area.Left + LogicalToDeviceUnits(saved.Left);
            top = area.Top + LogicalToDeviceUnits(saved.Top);
        }
        // A single tab row includes the outer settings margins and tab control border.
        int tabStripWidth = SettingsTabWidth() * _tabs.TabCount + SettingsPixels(34);
        int minimumWidth = Math.Max(LogicalToDeviceUnits(MinimumSettingsWidth), tabStripWidth);
        var minimum = new Size(Math.Min(area.Width, minimumWidth),
            Math.Min(area.Height, LogicalToDeviceUnits(MinimumSettingsHeight)));
        int width = Math.Clamp(LogicalToDeviceUnits(SettingsWidth > 0 ? SettingsWidth : DialogWidth),
            minimum.Width, area.Width);
        int height = Math.Clamp(LogicalToDeviceUnits(SettingsHeight > 0 ? SettingsHeight : DialogHeight + SettingsHeaderHeight),
            minimum.Height, area.Height);

        bool ignoreChanges = _ignoreSettingsSizeChanges;
        _ignoreSettingsSizeChanges = true;
        try
        {
            // Both the native sizing loop and programmatic resizes use these Form limits.
            if (MaximumSize != area.Size)
                MaximumSize = area.Size;
            if (MinimumSize != minimum)
                MinimumSize = minimum;
            Bounds = new Rectangle(Math.Clamp(left, area.Left, area.Right - width),
                Math.Clamp(top, area.Top, area.Bottom - height), width, height);
            _settingsGeometryReady = true;
        }
        finally
        {
            _lastSettingsOuterSize = Size;
            _ignoreSettingsSizeChanges = ignoreChanges;
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Size current = Size;
        if (_settingsGeometryReady && !_ignoreSettingsSizeChanges && WindowState == Forms.FormWindowState.Normal)
        {
            if (current.Width != _lastSettingsOuterSize.Width)
                SettingsWidth = ToLogicalUnits(current.Width);
            if (current.Height != _lastSettingsOuterSize.Height)
                SettingsHeight = ToLogicalUnits(current.Height);
        }
        _lastSettingsOuterSize = current;
    }

    private int GetSettingsResizeHit(IntPtr position)
    {
        if (!IsHandleCreated || IsDisposed || WindowState != Forms.FormWindowState.Normal)
            return 0;

        // WM_NCHITTEST stores signed screen coordinates in the two words of LPARAM.
        long packed = position.ToInt64();
        var screen = new Point(unchecked((short)packed), unchecked((short)(packed >> 16)));
        if (_settingsResizeGrip is { Visible: true } gripControl &&
            gripControl.RectangleToScreen(gripControl.ClientRectangle).Contains(screen))
            return HitBottomRight;
        if (!_useNikaSChrome)
            return 0;

        Point client = PointToClient(screen);
        if (!ClientRectangle.Contains(client))
            return 0;

        int grip = Math.Max(1, LogicalToDeviceUnits(SettingsResizeBorder));
        bool left = client.X < grip;
        bool right = client.X >= ClientSize.Width - grip;
        if (client.Y < grip)
            return left ? HitTopLeft : right ? HitTopRight : HitTop;
        if (client.Y >= ClientSize.Height - grip)
            return left ? HitBottomLeft : right ? HitBottomRight : HitBottom;
        return left ? HitLeft : right ? HitRight : 0;
    }

    private void BindResizeTarget(Forms.Control control)
    {
        // A docked child may otherwise win hit-testing on the outer edge of the client area.
        var target = new SettingsResizeTarget(this);
        control.HandleCreated += (_, _) => target.AssignHandle(control.Handle);
        control.HandleDestroyed += (_, _) =>
        {
            if (target.Handle != IntPtr.Zero)
                target.ReleaseHandle();
        };
        if (control.IsHandleCreated)
            target.AssignHandle(control.Handle);
        foreach (Forms.Control child in control.Controls)
            BindResizeTarget(child);
    }

    private sealed class SettingsSizingGrip : Forms.Control
    {
        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            base.OnPaint(e);
            int inset = LogicalToDeviceUnits(2);
            int right = ClientSize.Width - inset;
            int bottom = ClientSize.Height - inset;
            using var pen = new Pen(ForeColor, Math.Max(1f, DeviceDpi / 96f));
            foreach (int logical in new[] { 4, 8, 12 })
            {
                int length = LogicalToDeviceUnits(logical);
                e.Graphics.DrawLine(pen, right - length, bottom, right, bottom - length);
            }
        }
    }

    private sealed class SettingsResizeTarget(AgendaSettingsDialog owner) : Forms.NativeWindow
    {
        protected override void WndProc(ref Forms.Message message)
        {
            if (message.Msg == WmNcHitTest && owner.GetSettingsResizeHit(message.LParam) != 0)
            {
                message.Result = new IntPtr(HitTransparent);
                return;
            }
            base.WndProc(ref message);
        }
    }
}
