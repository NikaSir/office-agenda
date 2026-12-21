using System.Drawing;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private readonly List<DpiLayout> _settingsDpiLayout = [];
    private bool _settingsDpiLayoutReady;

    private int SettingsPixels(float logical) => (int)Math.Round(logical * DeviceDpi / 96d,
        MidpointRounding.AwayFromZero);

    private void CaptureSettingsDpiLayout()
    {
        // Capture the declared 96-DPI metrics before the form receives its first native layout.
        foreach (Forms.Control control in Controls)
            CaptureSettingsDpiLayout(control);
    }

    private void CaptureSettingsDpiLayout(Forms.Control control)
    {
        var table = control as Forms.TableLayoutPanel;
        _settingsDpiLayout.Add(new DpiLayout(control, control.Padding, control.Margin, control.MinimumSize,
            ReferenceEquals(control, _version) ? control.Height : null,
            table?.ColumnStyles.Cast<Forms.ColumnStyle>().Where(column => column.SizeType == Forms.SizeType.Absolute)
                .Select(column => (column, column.Width)).ToArray() ?? [],
            table?.RowStyles.Cast<Forms.RowStyle>().Where(row => row.SizeType == Forms.SizeType.Absolute)
                .Select(row => (row, row.Height)).ToArray() ?? []));

        // WinForms lays out the internal spinner and edit control of NumericUpDown itself.
        if (control is SettingsTimeInput or Forms.UpDownBase)
            return;

        foreach (Forms.Control child in control.Controls)
            CaptureSettingsDpiLayout(child);
    }

    private void ApplySettingsDpiLayout()
    {
        if (IsDisposed || Disposing)
            return;

        SuspendLayout();
        foreach (var layout in _settingsDpiLayout)
            layout.Control.SuspendLayout();

        try
        {
            foreach (var layout in _settingsDpiLayout)
                ApplyDpiMetrics(layout);

            foreach (var time in new[] { _workStart, _workEnd, _lunchStart, _lunchEnd })
                time.ApplyDpiLayout(SettingsPixels(90), SettingsPixels(17));
            ResizeTabs();
            ApplySettingsHeaderDpi();
            _settingsResizeGrip.Size = new Size(SettingsPixels(SettingsResizeGripSize), SettingsPixels(SettingsResizeGripSize));
        }
        finally
        {
            for (int index = _settingsDpiLayout.Count - 1; index >= 0; index--)
                _settingsDpiLayout[index].Control.ResumeLayout(performLayout: true);
            ResumeLayout(performLayout: true);
        }

        RefreshSettingsGeometry();
    }

    private void ApplyDpiMetrics(DpiLayout layout)
    {
        var control = layout.Control;
        control.Padding = DpiPadding(layout.Padding);
        control.Margin = DpiPadding(layout.Margin);
        control.MinimumSize = new Size(SettingsPixels(layout.MinimumSize.Width), SettingsPixels(layout.MinimumSize.Height));
        if (control is Forms.NumericUpDown)
        {
            int width = SettingsPixels(SettingsNumberWidth);
            control.MinimumSize = new Size(width, control.MinimumSize.Height);
            control.Width = width;
        }
        if (layout.Height is { } height)
            control.Height = SettingsPixels(height);

        foreach (var (column, columnWidth) in layout.Columns)
            column.Width = SettingsPixels(columnWidth);
        foreach (var (row, rowHeight) in layout.Rows)
            row.Height = SettingsPixels(rowHeight);
    }

    private Forms.Padding DpiPadding(Forms.Padding padding) => new(SettingsPixels(padding.Left),
        SettingsPixels(padding.Top), SettingsPixels(padding.Right), SettingsPixels(padding.Bottom));

    private sealed record DpiLayout(Forms.Control Control, Forms.Padding Padding, Forms.Padding Margin,
        Size MinimumSize, int? Height, (Forms.ColumnStyle Column, float Width)[] Columns,
        (Forms.RowStyle Row, float Height)[] Rows);
}
