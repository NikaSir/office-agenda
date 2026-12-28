using System.Drawing;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private sealed record SettingsColors(Color Surface, Color Field, Color Text, Color Secondary,
        Color Border, Color Divider, Color Focus, Color Hover, Color Selection, Color Error);

    private static readonly SettingsColors LightPalette = new(Color.White, Color.White, Ink, SecondaryInk,
        Color.FromArgb(167, 175, 185), SeparatorInk, Color.FromArgb(37, 99, 166),
        Color.FromArgb(243, 244, 246), Color.FromArgb(232, 236, 240), Color.FromArgb(151, 34, 31));

    private static readonly SettingsColors DarkPalette = new(Color.FromArgb(32, 38, 46), Color.FromArgb(41, 49, 58),
        Color.FromArgb(243, 244, 246), Color.FromArgb(185, 193, 203), Color.FromArgb(89, 102, 117),
        Color.FromArgb(89, 102, 117), Color.FromArgb(146, 196, 255), Color.FromArgb(52, 62, 74),
        Color.FromArgb(62, 78, 98), Color.FromArgb(255, 170, 161));

    private SettingsColors? _palette;
    private bool _lastHighContrast;
    private bool _appearancePosted;

    private void QueueAppearance()
    {
        if (IsDisposed || Disposing) return;
        // Initial construction is synchronous; while visible, change chrome only
        // after WinForms returns from the native combo notification.
        if (!IsHandleCreated || !Visible)
        {
            ApplyAppearance();
            return;
        }
        if (_appearancePosted) return;
        _appearancePosted = true;
        BeginInvoke((Action)(() =>
        {
            _appearancePosted = false;
            if (IsDisposed || Disposing || _appearance.DroppedDown || _colorMode.DroppedDown)
                return; // DropDownClosed posts the final selection again.
            ApplyAppearance();
        }));
    }
    private Forms.Control[] _nativeThemedControls = [];

    private AgendaColorMode ReadColorMode() => _colorMode.SelectedItem is Option<AgendaColorMode> option
        ? option.Value : AgendaColorMode.System;

    private void ApplyAppearance()
    {
        bool highContrast = Forms.SystemInformation.HighContrast;
        bool nikas = !highContrast &&
            _appearance.SelectedItem is Option<AgendaAppearance> { Value: AgendaAppearance.NikaS };
        bool dark = !highContrast && AgendaTheme.IsDark(ReadColorMode());
        bool changedDark = dark != (_palette == DarkPalette);
        _lastHighContrast = highContrast;
        _palette = dark ? DarkPalette : nikas ? LightPalette : null;

        BackColor = _palette?.Surface ?? SystemColors.Control;
        ForeColor = _palette?.Text ?? SystemColors.ControlText;
        foreach (Forms.TabPage tab in _tabs.TabPages)
        {
            tab.BackColor = BackColor;
            tab.UseVisualStyleBackColor = _palette is null;
        }
        _version.ForeColor = _palette?.Secondary ?? SystemColors.ControlText;
        _settingsResizeGrip.ForeColor = _version.ForeColor;
        _workHoursHint.ForeColor = _version.ForeColor;
        _conferenceEmpty.ForeColor = _version.ForeColor;
        _trueConfError.ForeColor = _conferenceError.ForeColor = _reminderError.ForeColor = _palette?.Error ?? SystemColors.ControlText;
        foreach (var button in new[] { _saveButton, _cancelButton, _resetButton, _addConference,
            _removeConference, _newTrueConf, _applyTrueConf, _removeTrueConf, _reminderBrowse, _reminderListen, _reminderStop })
            button.Palette = _palette;
        foreach (var choice in new[] { _side, _mode, _monitor, _appearance, _colorMode, _calendarScale, _view,
            _reminderMonitor, _reminderCorner, _soundEvent, _reminderSound, _preferTrueConf, _preferJitsi })
            choice.ApplyPalette(_palette);
        foreach (var time in new[] { _workStart, _workEnd, _lunchStart, _lunchEnd })
            time.ApplyPalette(_palette);
        foreach (var control in new Forms.Control[] { _opacity, _rows, _conferenceInput, _conferenceList,
            _reminderFirst, _reminderSecond, _reminderWave, _trueConfServer, _trueConfOrganization, _trueConfServers })
        {
            control.BackColor = _palette?.Field ?? Color.Empty;
            control.ForeColor = _palette?.Text ?? Color.Empty;
        }
        _conferenceList.BackgroundColor = _palette?.Field ?? SystemColors.Window;
        _conferenceList.GridColor = _palette?.Border ?? SystemColors.ControlDark;
        _conferenceList.DefaultCellStyle.BackColor = _palette?.Field ?? SystemColors.Window;
        _conferenceList.DefaultCellStyle.ForeColor = _palette?.Text ?? SystemColors.WindowText;
        _conferenceList.DefaultCellStyle.SelectionBackColor = _palette?.Selection ?? SystemColors.Highlight;
        _conferenceList.DefaultCellStyle.SelectionForeColor = _palette?.Text ?? SystemColors.HighlightText;
        _conferenceList.ColumnHeadersDefaultCellStyle.BackColor = _palette?.Surface ?? SystemColors.Control;
        _conferenceList.ColumnHeadersDefaultCellStyle.ForeColor = _palette?.Text ?? SystemColors.ControlText;
        if (changedDark)
            foreach (var control in _nativeThemedControls)
                ApplyNativeFieldTheme(control, dark);

        _tabs.ApplyPalette(_palette);
        _saveButton.Parent?.Invalidate();
        ApplyResetMenuPalette(dark);
        ApplySettingsChrome(nikas);
        if (changedDark && IsHandleCreated)
            ApplyWindowFrame();
    }

    private void InstallThemeHooks()
    {
        _nativeThemedControls = [_side, _mode, _monitor, _appearance, _colorMode, _calendarScale, _view, _opacity,
            _rows, _conferenceInput, _conferenceList, _preferTrueConf, _preferJitsi, _trueConfServer, _trueConfOrganization, _trueConfServers, _reminderMonitor, _reminderCorner, _soundEvent, _reminderSound,
            _reminderFirst, _reminderSecond, _reminderWave];
        foreach (var control in _nativeThemedControls)
            control.HandleCreated += (_, _) => ApplyNativeFieldTheme(control, _palette == DarkPalette);
    }

    private static void ApplyNativeFieldTheme(Forms.Control control, bool dark)
    {
        if (!control.IsHandleCreated)
            return;

        string? theme = dark ? "DarkMode_Explorer" : null;
        SetWindowTheme(control.Handle, theme, null);
        foreach (Forms.Control child in control.Controls)
            ApplyNativeFieldTheme(child, dark);
        if (control is Forms.ComboBox)
        {
            var combo = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
            if (GetComboBoxInfo(control.Handle, ref combo) && combo.List != IntPtr.Zero)
                SetWindowTheme(combo.List, theme, null);
        }
    }

    private void ApplyResetMenuPalette(bool dark)
    {
        _resetMenu.BackColor = dark ? DarkPalette.Field : Color.Empty;
        _resetMenu.ForeColor = dark ? DarkPalette.Text : Color.Empty;
        foreach (Forms.ToolStripItem item in _resetMenu.Items)
            item.ForeColor = _resetMenu.ForeColor;
        if (dark)
            _resetMenu.Renderer = new Forms.ToolStripProfessionalRenderer(new DarkMenuColors()) { RoundedEdges = false };
        else
            _resetMenu.RenderMode = Forms.ToolStripRenderMode.ManagerRenderMode;
    }

    private bool ShowDarkPrompt(string message, bool confirm)
    {
        using var prompt = new Forms.Form
        {
            Text = Text,
            Font = _interfaceFont,
            AutoScaleDimensions = new SizeF(96, 96),
            AutoScaleMode = Forms.AutoScaleMode.Dpi,
            FormBorderStyle = Forms.FormBorderStyle.FixedDialog,
            StartPosition = Forms.FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(420, 120),
            BackColor = DarkPalette.Surface,
            ForeColor = DarkPalette.Text
        };
        prompt.HandleCreated += (_, _) => SetNativeTitleDark(prompt.Handle, dark: true);
        var commands = new Forms.FlowLayoutPanel
        {
            Dock = Forms.DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = Forms.FlowDirection.RightToLeft,
            Padding = new Forms.Padding(12, 6, 12, 8),
            WrapContents = false
        };
        var close = new SettingsButton(confirm ? "Нет" : "ОК", SettingsButtonKind.Neutral, 82)
        {
            Palette = DarkPalette,
            DialogResult = confirm ? Forms.DialogResult.No : Forms.DialogResult.OK
        };
        commands.Controls.Add(close);
        if (confirm)
            commands.Controls.Add(new SettingsButton("Да", SettingsButtonKind.Primary, 82)
                { Palette = DarkPalette, DialogResult = Forms.DialogResult.Yes });
        prompt.Controls.Add(new Forms.Label
        {
            Text = message,
            Dock = Forms.DockStyle.Fill,
            Padding = new Forms.Padding(16, 10, 16, 0),
            TextAlign = ContentAlignment.MiddleLeft
        });
        prompt.Controls.Add(commands);
        prompt.AcceptButton = prompt.CancelButton = close;
        return prompt.ShowDialog(this) == Forms.DialogResult.Yes;
    }

    private sealed class DarkMenuColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => DarkPalette.Field;
        public override Color ImageMarginGradientBegin => DarkPalette.Field;
        public override Color ImageMarginGradientMiddle => DarkPalette.Field;
        public override Color ImageMarginGradientEnd => DarkPalette.Field;
        public override Color MenuItemSelected => DarkPalette.Selection;
        public override Color MenuItemBorder => DarkPalette.Border;
        public override Color MenuBorder => DarkPalette.Border;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComboBoxInfo
    {
        internal int Size;
        internal Rectangle Item;
        internal Rectangle Button;
        internal int ButtonState;
        internal IntPtr Combo;
        internal IntPtr Edit;
        internal IntPtr List;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetComboBoxInfo(IntPtr handle, ref ComboBoxInfo info);

    [DllImport("uxtheme.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr handle, string? appName, string? ids);
}
