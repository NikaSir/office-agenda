using System.Drawing;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private const int WmNcCalcSize = 0x0083;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int HitCaption = 2;
    private const int SettingsHeaderHeight = 53;
    private const uint RefreshFrame = 0x0037; // FRAMECHANGED without moving, sizing or activating the window.
    private const int DwmCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmUseImmersiveDarkMode = 20;
    private static readonly Color HeaderBackground = Color.FromArgb(255, 233, 168);
    private Forms.TableLayoutPanel? _settingsHeader;
    private Forms.Label? _settingsTitle;
    private Forms.PictureBox? _settingsIcon;
    private SettingsButton? _settingsClose;
    private Font? _settingsTitleFont;
    private bool _useNikaSChrome;

    private void InstallSettingsHeader()
    {
        var header = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Top,
            Height = SettingsHeaderHeight,
            BackColor = HeaderBackground,
            Padding = new Forms.Padding(17, 0, 10, 0),
            ColumnCount = 3,
            RowCount = 1,
            Visible = false
        };
        header.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Absolute, 43));
        header.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        header.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Absolute, 36));
        header.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));

        using var iconStream = System.Windows.Application.GetResourceStream(
            new Uri("/OfficeAgenda;component/Agenda.ico", UriKind.Relative))?.Stream;
        if (iconStream is not null)
        {
            using var resourceIcon = new Icon(iconStream);
            var windowIcon = (Icon)resourceIcon.Clone();
            Icon = windowIcon;
            header.Disposed += (_, _) => windowIcon.Dispose();
        }

        var icon = new Forms.PictureBox
        {
            Size = new Size(33, 33),
            Anchor = Forms.AnchorStyles.Left,
            Margin = Forms.Padding.Empty
        };
        icon.Paint += (_, e) =>
        {
            if (Icon is { } windowIcon)
                e.Graphics.DrawIcon(windowIcon, icon.ClientRectangle);
        };

        _settingsTitleFont = new Font("Segoe UI Semibold", 14.5f, FontStyle.Regular, GraphicsUnit.Point);
        header.Disposed += (_, _) => _settingsTitleFont?.Dispose();
        var title = new Forms.Label
        {
            Text = Text,
            Font = _settingsTitleFont,
            ForeColor = Ink,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            UseMnemonic = false,
            Dock = Forms.DockStyle.Fill,
            Margin = Forms.Padding.Empty
        };
        var close = new SettingsButton(string.Empty, SettingsButtonKind.Close, 34)
        {
            AccessibleName = "Закрыть",
            Palette = LightPalette,
            CausesValidation = false,
            AutoSize = false,
            Size = new Size(34, 34),
            Anchor = Forms.AnchorStyles.Right,
            Margin = Forms.Padding.Empty
        };
        close.Click += (_, _) =>
        {
            DialogResult = Forms.DialogResult.Cancel;
            Close();
        };

        header.Controls.Add(icon, 0, 0);
        header.Controls.Add(title, 1, 0);
        header.Controls.Add(close, 2, 0);
        header.MouseDown += DragSettingsWindow;
        icon.MouseDown += DragSettingsWindow;
        title.MouseDown += DragSettingsWindow;
        _settingsHeader = header;
        _settingsTitle = title;
        _settingsIcon = icon;
        _settingsClose = close;
        Controls.Add(header);
    }

    private void ApplySettingsHeaderDpi()
    {
        if (_settingsHeader is null || _settingsTitle is null || _settingsIcon is null || _settingsClose is null)
            return;

        _settingsHeader.Height = SettingsPixels(SettingsHeaderHeight);
        _settingsHeader.Padding = new Forms.Padding(SettingsPixels(17), 0, SettingsPixels(10), 0);
        _settingsHeader.ColumnStyles[0].Width = SettingsPixels(43);
        _settingsHeader.ColumnStyles[2].Width = SettingsPixels(36);
        _settingsIcon.Size = new Size(SettingsPixels(33), SettingsPixels(33));
        var closeSize = new Size(SettingsPixels(34), SettingsPixels(34));
        _settingsClose.MinimumSize = closeSize;
        _settingsClose.Size = closeSize;
    }

    private void ApplySettingsChrome(bool styled)
    {
        if (_settingsHeader is null || _useNikaSChrome == styled)
            return;

        _useNikaSChrome = styled;
        _settingsHeader.Visible = styled;
        if (IsHandleCreated && Visible)
        {
            bool ignoreChanges = _ignoreSettingsSizeChanges;
            _ignoreSettingsSizeChanges = true;
            try
            {
                ApplyWindowFrame();
                RefreshSettingsGeometry();
            }
            finally
            {
                _ignoreSettingsSizeChanges = ignoreChanges;
            }
        }
    }

    protected override void WndProc(ref Forms.Message message)
    {
        if (_useNikaSChrome && message.Msg == WmNcCalcSize)
        {
            // Keep the native dialog styles for keyboard and modality. Paint the title in client space.
            message.Result = IntPtr.Zero;
            return;
        }

        if (message.Msg == WmNcHitTest)
        {
            int hit = GetSettingsResizeHit(message.LParam);
            if (hit != 0)
            {
                message.Result = new IntPtr(hit);
                return;
            }
        }

        if (message.Msg == WmEnterSizeMove)
            _settingsInSizeMove = true;

        bool ignoreChanges = _ignoreSettingsSizeChanges;
        _ignoreSettingsSizeChanges |= message.Msg == WmDpiChanged;
        try
        {
            base.WndProc(ref message);
        }
        finally
        {
            _ignoreSettingsSizeChanges = ignoreChanges;
        }

        if (message.Msg == WmExitSizeMove)
        {
            _settingsInSizeMove = false;
            RefreshSettingsGeometry();
        }
    }

    private void ApplyWindowFrame()
    {
        // The DWM hints are optional on Windows versions without rounded window corners.
        int corners = _useNikaSChrome ? 2 : 0;
        int border = _useNikaSChrome ? ColorTranslator.ToWin32(_palette?.Divider ?? SeparatorInk) : -1;
        SetNativeTitleDark(Handle, _palette == DarkPalette && !_useNikaSChrome);
        DwmSetWindowAttribute(Handle, DwmCornerPreference, ref corners, sizeof(int));
        DwmSetWindowAttribute(Handle, DwmBorderColor, ref border, sizeof(int));
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, RefreshFrame);
    }

    private static void SetNativeTitleDark(IntPtr handle, bool dark)
    {
        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref value, sizeof(int));
    }

    private void DragSettingsWindow(object? sender, Forms.MouseEventArgs e)
    {
        if (sender is not Forms.Control control || e.Button != Forms.MouseButtons.Left)
            return;

        Point screen = control.PointToScreen(e.Location);
        ReleaseCapture();
        SendMessage(Handle, WmNcLeftButtonDown, new IntPtr(HitCaption),
            new IntPtr(unchecked((screen.Y << 16) | (screen.X & 0xFFFF))));
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
}
