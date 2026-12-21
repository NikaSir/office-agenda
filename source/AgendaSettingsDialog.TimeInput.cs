using System.Drawing;
using System.Globalization;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private sealed class SettingsTimeInput : Forms.Panel
    {
        private readonly Forms.DateTimePicker _native = new()
        {
            Dock = Forms.DockStyle.Top,
            Format = Forms.DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true
        };
        private readonly Forms.MaskedTextBox _edit = new()
        {
            Anchor = Forms.AnchorStyles.Left | Forms.AnchorStyles.Right,
            BorderStyle = Forms.BorderStyle.None,
            Culture = CultureInfo.InvariantCulture,
            InsertKeyMode = Forms.InsertKeyMode.Overwrite,
            Mask = "00:00",
            Margin = new Forms.Padding(3, 0, 2, 0)
        };
        private readonly Forms.TableLayoutPanel _maskedEditor = new()
        {
            Dock = Forms.DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Forms.Padding(1),
            TabStop = false,
            Visible = false
        };
        private readonly SettingsTimeSpinner _spinner;
        private SettingsColors? _palette;
        private bool _sync;
        private bool _usesMask;

        public SettingsTimeInput()
        {
            Width = 90;
            TabStop = false;
            Anchor = Forms.AnchorStyles.Left;
            _maskedEditor.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
            _maskedEditor.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Absolute, 17));
            _maskedEditor.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));
            _maskedEditor.Controls.Add(_edit, 0, 0);
            _spinner = new SettingsTimeSpinner(AdjustTime)
            {
                Dock = Forms.DockStyle.Fill,
                Margin = Forms.Padding.Empty,
                TabStop = false
            };
            _maskedEditor.Controls.Add(_spinner, 1, 0);
            _maskedEditor.Paint += (_, e) => Forms.ControlPaint.DrawBorder(e.Graphics, _maskedEditor.ClientRectangle,
                _edit.Focused ? _palette?.Focus ?? SystemColors.Highlight : _palette?.Border ?? SystemColors.WindowFrame,
                Forms.ButtonBorderStyle.Solid);
            Controls.Add(_native);
            Controls.Add(_maskedEditor);

            // DateTimePicker updates its preferred height after raising FontChanged.
            _native.SizeChanged += (_, _) => FitEditorHeight();
            _edit.FontChanged += (_, _) => FitEditorHeight();
            HandleCreated += (_, _) => FitEditorHeight();
            DpiChangedAfterParent += (_, _) => FitEditorHeight();
            FitEditorHeight();
            _native.ValueChanged += (_, _) =>
            {
                if (!_sync)
                    _edit.Text = Time.ToString("HH:mm", CultureInfo.InvariantCulture);
            };
            _edit.TextChanged += (_, _) =>
            {
                if (!_sync && _usesMask && TryReadEntry(out var time))
                {
                    SetNativeTime(time);
                    UpdateEditor();
                }
            };
            _edit.GotFocus += (_, _) => _maskedEditor.Invalidate();
            _edit.LostFocus += (_, _) =>
            {
                _maskedEditor.Invalidate();
                if (_palette != DarkPalette && IsHandleCreated && !Disposing && !IsDisposed)
                    BeginInvoke((Action)UpdateEditor);
            };
            _edit.KeyDown += (_, e) =>
            {
                if (e.KeyCode is not (Forms.Keys.Up or Forms.Keys.Down))
                    return;
                e.SuppressKeyPress = true;
                AdjustTime(e.KeyCode == Forms.Keys.Up ? 1 : -1);
            };
        }

        public TimeOnly Time => new(_native.Value.Hour, _native.Value.Minute);

        public void ApplyDpiLayout(int width, int spinnerWidth)
        {
            Width = width;
            _maskedEditor.ColumnStyles[1].Width = spinnerWidth;
            FitEditorHeight();
        }

        private void FitEditorHeight()
        {
            int maskedHeight = _edit.PreferredHeight + _maskedEditor.Padding.Vertical;
            Height = Math.Max(_native.PreferredHeight, maskedHeight) + LogicalToDeviceUnits(2);
        }

        public void NameEditor(string name)
        {
            _native.AccessibleName = name;
            _edit.AccessibleName = name;
        }

        public void SetTime(TimeOnly value)
        {
            SetNativeTime(value);
            _edit.Text = value.ToString("HH:mm", CultureInfo.InvariantCulture);
            UpdateEditor();
        }

        public bool HasValidEntry() => !_usesMask || TryReadEntry(out _);

        public void ApplyPalette(SettingsColors? palette)
        {
            _palette = palette;
            var field = palette?.Field ?? SystemColors.Window;
            _maskedEditor.BackColor = _edit.BackColor = field;
            _edit.ForeColor = palette?.Text ?? SystemColors.WindowText;
            _spinner.ApplyPalette(palette);
            _maskedEditor.Invalidate();
            UpdateEditor();
        }

        private void UpdateEditor()
        {
            if (Disposing || IsDisposed)
                return;

            // A draft remains visible until it is valid and editing has finished.
            bool useMask = _palette == DarkPalette || !HasValidEntry() || (_usesMask && _edit.Focused);
            if (_usesMask == useMask)
                return;

            bool nativeHadFocus = _native.ContainsFocus;
            _usesMask = useMask;
            _maskedEditor.Visible = useMask;
            if (useMask && nativeHadFocus)
                _edit.Focus();
            _native.Visible = !useMask;
        }

        public void FocusEditor()
        {
            if (_usesMask)
            {
                _edit.Focus();
                _edit.SelectAll();
            }
            else
            {
                _native.Focus();
            }
        }

        private bool TryReadEntry(out TimeOnly value) => TimeOnly.TryParseExact(_edit.Text, "HH:mm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

        private void SetNativeTime(TimeOnly value)
        {
            _sync = true;
            try
            {
                _native.Value = DateTime.Today.Add(value.ToTimeSpan());
            }
            finally
            {
                _sync = false;
            }
        }

        private void AdjustTime(int increment)
        {
            bool hours = _edit.SelectionStart < 3;
            var value = Time;
            _edit.Focus();
            SetTime(hours ? value.AddHours(increment) : value.AddMinutes(increment));
            _edit.Select(hours ? 0 : 3, 2);
        }
    }

    private sealed class SettingsTimeSpinner(Action<int> adjust) : Forms.Control
    {
        private SettingsColors? _palette;

        public void ApplyPalette(SettingsColors? palette)
        {
            _palette = palette;
            Invalidate();
        }

        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            int middle = Height / 2;
            e.Graphics.Clear(_palette?.Hover ?? SystemColors.Control);
            using var divider = new Pen(_palette?.Border ?? SystemColors.WindowFrame);
            e.Graphics.DrawLine(divider, 0, 0, 0, Height);
            e.Graphics.DrawLine(divider, 1, middle, Width, middle);

            int center = Width / 2;
            int width = LogicalToDeviceUnits(3);
            int height = LogicalToDeviceUnits(2);
            using var ink = new SolidBrush(Enabled ? _palette?.Text ?? SystemColors.ControlText
                : _palette?.Secondary ?? SystemColors.GrayText);
            int upper = middle / 2;
            int lower = middle + upper;
            e.Graphics.FillPolygon(ink, [new Point(center - width, upper + height),
                new Point(center, upper - height), new Point(center + width, upper + height)]);
            e.Graphics.FillPolygon(ink, [new Point(center - width, lower - height),
                new Point(center, lower + height), new Point(center + width, lower - height)]);
        }

        protected override void OnMouseDown(Forms.MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == Forms.MouseButtons.Left)
                adjust(e.Y < Height / 2 ? 1 : -1);
        }

    }
}
