using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog : Forms.Form
{
    private const int DialogWidth = 612;
    private const int DialogHeight = 466;
    private const int SettingsLabelWidth = 174;
    private const int SettingsNumberWidth = 78;
    private static readonly Color Ink = Color.FromArgb(32, 38, 46);
    private static readonly Color SecondaryInk = Color.FromArgb(80, 91, 105);
    private static readonly Color Accent = Color.FromArgb(245, 196, 67);
    private static readonly Color SeparatorInk = Color.FromArgb(209, 213, 219);
    private readonly Font _interfaceFont = new("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font _settingsTabFont = new("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font _selectedSettingsTabFont = new("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly Font _headingFont = new("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly Font _versionFont = new("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly SettingsTabs _tabs = new()
    {
        Dock = Forms.DockStyle.Fill,
        SizeMode = Forms.TabSizeMode.Fixed,
        DrawMode = Forms.TabDrawMode.OwnerDrawFixed
    };
    private readonly Forms.Panel _tabArea = new() { Dock = Forms.DockStyle.Fill, Padding = new Forms.Padding(12, 6, 12, 0) };
    private readonly SettingsChoice _side = Choice(
        ("Слева", DockSide.Left), ("Справа", DockSide.Right));
    private readonly SettingsChoice _mode = Choice(
        ("Всегда сверху", DockMode.Pinned), ("Из-за края", DockMode.AutoHide));
    private readonly SettingsChoice _monitor = Choice<string?>(("По указателю при запуске", null));
    private readonly SettingsChoice _appearance = Choice(
        ("Office Tools", AgendaAppearance.NikaS), ("Классическое", AgendaAppearance.Classic));
    private readonly SettingsChoice _colorMode = Choice(
        ("Системная", AgendaColorMode.System), ("Светлая", AgendaColorMode.Light), ("Тёмная", AgendaColorMode.Dark));
    private readonly SettingsChoice _calendarScale = Choice(AgendaCalendarScale.Percentages
        .Select(percent => ($"{percent}%", percent)).ToArray());
    private readonly SettingsChoice _view = Choice(
        ("Шкала времени", AgendaViewMode.Timeline), ("Список встреч", AgendaViewMode.List),
        ("Рабочее время", AgendaViewMode.WorkHours));
    private readonly Forms.NumericUpDown _opacity = Number(35, 100);
    private readonly Forms.NumericUpDown _rows = Number(1, 3);
    private readonly SettingsTimeInput _workStart = new() { Enabled = false };
    private readonly SettingsTimeInput _workEnd = new() { Enabled = false };
    private readonly SettingsTimeInput _lunchStart = new();
    private readonly SettingsTimeInput _lunchEnd = new();
    private readonly Forms.Label _workHoursHint = new()
    {
        Text = "В режимах со шкалой",
        AutoSize = true,
        Anchor = Forms.AnchorStyles.Left,
        Margin = new Forms.Padding(8, 3, 0, 3)
    };
    private readonly Forms.TabPage _panelTab;
    private readonly Forms.TabPage _calendarTab;
    private readonly Forms.TabPage _conferenceLinksTab;
    private readonly Forms.TabPage _conferenceLaunchTab;
    private readonly Forms.TabPage _reminderTab;
    private readonly SettingsButton _saveButton = new("Сохранить", SettingsButtonKind.Primary, 108);
    private readonly SettingsButton _cancelButton = new("Отмена", SettingsButtonKind.Neutral, 94)
    {
        DialogResult = Forms.DialogResult.Cancel
    };
    private readonly SettingsButton _resetButton = new("Сбросить…", SettingsButtonKind.Neutral, 96);
    private readonly Forms.ContextMenuStrip _resetMenu = new();
    private readonly Forms.Label _version = new()
    {
        AutoSize = true,
        Anchor = Forms.AnchorStyles.Left,
        Padding = new Forms.Padding(3, 0, 3, 3),
        TextAlign = ContentAlignment.BottomLeft
    };
    private AgendaPreferences _draft;

    public AgendaSettingsDialog(AgendaPreferences preferences, IReadOnlyList<AgendaMonitor> monitors)
    {
        _draft = preferences with { };
        Text = "Настройки календаря";
        Font = _interfaceFont;
        _tabs.Font = _settingsTabFont;
        _saveButton.Font = _headingFont;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = Forms.AutoScaleMode.Dpi;
        ClientSize = new Size(DialogWidth, DialogHeight);
        FormBorderStyle = Forms.FormBorderStyle.Sizable;
        StartPosition = Forms.FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        foreach (var monitor in monitors)
            _monitor.Items.Add(new Option<string?>(monitor.Label, monitor.DeviceName));
        if (preferences.MonitorDeviceName is { } savedDevice && !monitors.Any(monitor =>
                StringComparer.OrdinalIgnoreCase.Equals(monitor.DeviceName, savedDevice)))
        {
            _monitor.Items.Add(new Option<string?>($"Недоступный монитор ({savedDevice})", savedDevice));
        }

        _opacity.AccessibleName = "Непрозрачность фона";
        _opacity.AccessibleDescription = "От 35 до 100 процентов. Меняет фон панели.";
        _panelTab = MakeTab("Общие",
            ("Внешний вид", [("Оформление", _appearance),
                ("Цветовой режим", _colorMode),
                ("Масштаб календаря", _calendarScale),
                ("Непрозрачность фона", Inline(_opacity, InlineLabel("%")))]),
            ("Размещение", [("Сторона экрана", _side), ("Режим показа", _mode), ("Монитор", _monitor)]));
        _calendarTab = MakeTab("Календарь",
            ("Отображение", [("Вид календаря", _view), ("Рядов по вертикали", _rows)]),
            ("Рабочий день", [("Часы работы", TimeRange(_workStart, _workEnd, "рабочего дня", _workHoursHint)),
                ("Обед", TimeRange(_lunchStart, _lunchEnd, "обеда"))]));
        _conferenceLinksTab = MakeConferenceLinksTab();
        _conferenceLaunchTab = MakeConferenceLaunchTab();
        _reminderTab = MakeRemindersTab(monitors, preferences.Reminders);
        _view.SelectedIndexChanged += (_, _) => UpdateWorkHoursControls();

        _tabs.TabPages.AddRange([_panelTab, _calendarTab, _conferenceLinksTab, _conferenceLaunchTab, _reminderTab]);
        _tabs.HandleCreated += (_, _) => ResizeTabs();
        _tabs.DpiChangedAfterParent += (_, _) => ResizeTabs();
        _tabs.DrawItem += DrawTab;
        _tabs.SelectedIndexChanged += (_, _) => _tabs.Invalidate();
        _tabs.GotFocus += (_, _) => _tabs.Invalidate();
        _tabs.LostFocus += (_, _) => _tabs.Invalidate();
        _appearance.SelectedIndexChanged += (_, _) => QueueAppearance();
        _colorMode.SelectedIndexChanged += (_, _) => QueueAppearance();
        _appearance.DropDownClosed += (_, _) => QueueAppearance();
        _colorMode.DropDownClosed += (_, _) => QueueAppearance();

        _resetMenu.Font = _interfaceFont;
        _resetMenu.Items.Add(new Forms.ToolStripMenuItem("Эта вкладка", null, RestoreActiveTab)
        {
            AccessibleDescription = "Восстанавливает настройки открытой вкладки."
        });
        _resetMenu.Items.Add(new Forms.ToolStripMenuItem("Все настройки", null, RestoreAll)
        {
            AccessibleDescription = "Восстанавливает настройки всех вкладок и размеры панели."
        });
        _resetButton.AccessibleDescription = "Выбрать, какие настройки восстановить по умолчанию.";
        _resetButton.Click += (_, _) => _resetMenu.Show(_resetButton, Point.Empty, Forms.ToolStripDropDownDirection.AboveRight);
        _saveButton.Click += AcceptSettings;

        var footer = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 2,
            Padding = new Forms.Padding(15, 8, 6, 8)
        };
        footer.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        footer.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        footer.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        footer.Controls.Add(_resetButton, 0, 1);
        footer.Controls.Add(_cancelButton, 1, 1);
        footer.Controls.Add(_saveButton, 2, 1);
        footer.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        footer.Controls.Add(_settingsResizeGrip, 3, 1);
        footer.Paint += (_, e) =>
        {
            if (_palette is not { } palette)
                return;
            using var divider = new Pen(palette.Divider);
            e.Graphics.DrawLine(divider, 0, 0, footer.ClientSize.Width, 0);
        };
        _version.Text = $"Версия {AgendaApplicationInfo.Version}";
        _version.Font = _versionFont;
        _tabArea.Controls.Add(_tabs);
        footer.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        footer.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        footer.Controls.Add(_version, 0, 0);
        footer.SetColumnSpan(_version, 4);
        Controls.Add(_tabArea);
        Controls.Add(footer);
        CaptureSettingsDpiLayout();
        InstallSettingsHeader();
        InitializeSettingsGeometry(preferences);
        InstallThemeHooks();
        AcceptButton = _saveButton;
        CancelButton = _cancelButton;

        LoadPanel(preferences);
        LoadCalendar(preferences);
        LoadConferenceDomains(preferences);
        LoadConferenceLaunch(preferences);
        LoadReminders(preferences.Reminders);
    }

    internal void SelectCalendarTab() => _tabs.SelectedTab = _calendarTab;

    internal void SelectConferenceTab() => _tabs.SelectedTab = _conferenceLinksTab;

    internal void SelectConferenceLaunchTab() => _tabs.SelectedTab = _conferenceLaunchTab;

    internal void SelectRemindersTab() => _tabs.SelectedTab = _reminderTab;

    internal void RefreshSystemAppearance()
    {
        bool highContrast = Forms.SystemInformation.HighContrast;
        if (highContrast != _lastHighContrast || (!highContrast && ReadColorMode() == AgendaColorMode.System &&
            AgendaTheme.IsDark(AgendaColorMode.System) != (_palette == DarkPalette)))
        {
            QueueAppearance();
        }
    }

    public AgendaPreferences Preferences
    {
        get
        {
            var workHours = ReadWorkHours();
            var servers = ReadTrueConfServers();
            var firstServer = servers.FirstOrDefault();
            return _draft with
            {
                Side = Selected<DockSide>(_side),
                Mode = Selected<DockMode>(_mode),
                Appearance = Selected<AgendaAppearance>(_appearance),
                ColorMode = Selected<AgendaColorMode>(_colorMode),
                CalendarScale = Selected<int>(_calendarScale),
                SettingsWidth = SettingsWidth,
                SettingsHeight = SettingsHeight,
                SettingsLocation = _settingsLocation,
                MonitorDeviceName = Selected<string?>(_monitor),
                BackgroundOpacity = (double)_opacity.Value / 100,
                ViewMode = Selected<AgendaViewMode>(_view),
                Rows = (int)_rows.Value,
                WorkHours = workHours.IsValid ? workHours : _draft.WorkHours,
                LunchBreak = ReadLunchBreak(),
                Reminders = ReadReminders(),
                ConferenceDomains = ReadConferenceDomains(),
                ConferenceOwners = ReadConferenceOwners(),
                PreferTrueConf = Selected<bool>(_preferTrueConf),
                PreferJitsi = Selected<bool>(_preferJitsi),
                TrueConfServers = servers,
                TrueConfServer = firstServer?.Host ?? "",
                TrueConfShortLinks = firstServer?.ShortLinks ?? false
            };
        }
    }

    private void LoadPanel(AgendaPreferences preferences)
    {
        Select(_appearance, preferences.Appearance);
        Select(_colorMode, preferences.ColorMode);
        Select(_calendarScale, AgendaCalendarScale.Normalize(preferences.CalendarScale));
        Select(_side, preferences.Side);
        Select(_mode, preferences.Mode);
        Select(_monitor, preferences.MonitorDeviceName, StringComparer.OrdinalIgnoreCase);
        _opacity.Value = Math.Clamp((decimal)Math.Round(preferences.BackgroundOpacity * 100),
            _opacity.Minimum, _opacity.Maximum);
    }

    private void LoadCalendar(AgendaPreferences preferences)
    {
        Select(_view, preferences.ViewMode);
        _rows.Value = Math.Clamp(preferences.Rows, _rows.Minimum, _rows.Maximum);
        _workStart.SetTime(preferences.WorkHours.Start);
        _workEnd.SetTime(preferences.WorkHours.End);
        _lunchStart.SetTime(preferences.LunchBreak.Start);
        _lunchEnd.SetTime(preferences.LunchBreak.End);
    }

    private void UpdateWorkHoursControls()
    {
        bool enabled = _view.SelectedItem is Option<AgendaViewMode> { Value: AgendaViewMode.Timeline or AgendaViewMode.WorkHours };
        _workStart.Enabled = enabled;
        _workEnd.Enabled = enabled;
        _workHoursHint.Visible = !enabled;
    }

    private AgendaWorkHours ReadWorkHours() => new(_workStart.Time, _workEnd.Time);

    private AgendaLunchBreak ReadLunchBreak() => new(_lunchStart.Time, _lunchEnd.Time);

    private void AcceptSettings(object? sender, EventArgs e)
    {
        foreach (var time in new[] { _workStart, _workEnd, _lunchStart, _lunchEnd })
        {
            if (time.Enabled && !time.HasValidEntry())
            {
                ShowTimeError("Введите время в формате ЧЧ:ММ, от 00:00 до 23:59.", time);
                return;
            }
        }
        if (Selected<AgendaViewMode>(_view) != AgendaViewMode.List && !ReadWorkHours().IsValid)
        {
            ShowTimeError("Начало рабочего дня должно быть раньше окончания.", _workEnd);
            return;
        }

        if (!ReadLunchBreak().IsValid)
        {
            ShowTimeError("Начало обеда должно быть раньше окончания.", _lunchEnd);
            return;
        }

        if (ValidateReminders() && _conferenceList.EndEdit() && TryAddConferenceDomain() && ApplyTrueConfDraft())
            DialogResult = Forms.DialogResult.OK;
    }

    private void ShowTimeError(string message, SettingsTimeInput picker)
    {
        _tabs.SelectedTab = _calendarTab;
        if (_palette == DarkPalette)
            ShowDarkPrompt(message, confirm: false);
        else
            Forms.MessageBox.Show(this, message, Text, Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Warning);
        picker.FocusEditor();
    }

    private void RestoreActiveTab(object? sender, EventArgs e)
    {
        var active = _tabs.SelectedTab;
        if (active is null || !Confirm($"Восстановить настройки вкладки «{active.Text}» по умолчанию?"))
            return;

        var defaults = new AgendaPreferences();
        if (active == _panelTab)
            LoadPanel(defaults);
        else if (active == _conferenceLinksTab)
            LoadConferenceDomains(defaults);
        else if (active == _conferenceLaunchTab)
            LoadConferenceLaunch(defaults);
        else if (active == _reminderTab)
            LoadReminders(defaults.Reminders);
        else
        {
            _draft = _draft with { WorkHours = defaults.WorkHours };
            LoadCalendar(defaults);
        }
    }

    private void RestoreAll(object? sender, EventArgs e)
    {
        if (!Confirm("Восстановить все настройки и размеры панели по умолчанию?"))
            return;

        _draft = new AgendaPreferences();
        LoadPanel(_draft);
        LoadCalendar(_draft);
        LoadConferenceDomains(_draft);
        LoadConferenceLaunch(_draft);
        LoadReminders(_draft.Reminders);
    }

    private bool Confirm(string message) => _palette == DarkPalette
        ? ShowDarkPrompt(message, confirm: true)
        : Forms.MessageBox.Show(this, message, Text, Forms.MessageBoxButtons.YesNo,
            Forms.MessageBoxIcon.Question, Forms.MessageBoxDefaultButton.Button2) == Forms.DialogResult.Yes;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_useNikaSChrome || _palette == DarkPalette)
            ApplyWindowFrame();
        _settingsDpiLayoutReady = true;
        ApplySettingsDpiLayout();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_tabs.SelectedTab == _calendarTab)
            _view.Select();
        else if (_tabs.SelectedTab == _conferenceLinksTab)
            _conferenceInput.Select();
        else if (_tabs.SelectedTab == _conferenceLaunchTab)
            _preferTrueConf.Select();
        else if (_tabs.SelectedTab == _reminderTab)
            _soundEvent.Select();
        else
            _appearance.Select();
    }

    protected override void OnDpiChanged(Forms.DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_settingsDpiLayoutReady)
            BeginInvoke((Action)ApplySettingsDpiLayout);
    }

    private int SettingsTabWidth()
    {
        int width = SettingsPixels(104);
        foreach (Forms.TabPage tab in _tabs.TabPages)
            width = Math.Max(width, Forms.TextRenderer.MeasureText(tab.Text, _selectedSettingsTabFont).Width + SettingsPixels(12));
        return width;
    }

    private void ResizeTabs() => _tabs.ItemSize = new Size(SettingsTabWidth(), SettingsPixels(38));

    private void DrawTab(object? sender, Forms.DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _tabs.TabCount)
            return;

        bool selected = e.Index == _tabs.SelectedIndex;
        bool highContrast = Forms.SystemInformation.HighContrast;
        Color background;
        Color foreground;
        if (highContrast)
        {
            background = selected ? SystemColors.Highlight : SystemColors.Control;
            foreground = selected ? SystemColors.HighlightText : SystemColors.ControlText;
        }
        else if (_palette is { } palette)
        {
            background = palette.Surface;
            foreground = palette.Text;
        }
        else
        {
            background = selected ? Color.FromArgb(30, 86, 155) : Color.FromArgb(240, 244, 249);
            foreground = selected ? Color.White : Color.FromArgb(30, 44, 60);
        }
        using var fill = new SolidBrush(background);
        e.Graphics.FillRectangle(fill, e.Bounds);
        if (_palette is not null && selected && !highContrast)
        {
            int height = SettingsPixels(3);
            using var accent = new SolidBrush(Accent);
            e.Graphics.FillRectangle(accent, e.Bounds.Left, e.Bounds.Bottom - height, e.Bounds.Width, height);
        }
        Forms.TextRenderer.DrawText(e.Graphics, _tabs.TabPages[e.Index].Text,
            selected ? _selectedSettingsTabFont : _settingsTabFont, e.Bounds, foreground,
            Forms.TextFormatFlags.HorizontalCenter | Forms.TextFormatFlags.VerticalCenter |
            Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.EndEllipsis);

        if ((e.State & Forms.DrawItemState.Focus) != 0)
            Forms.ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -4, -4),
                foreground, background);
    }

    private Forms.TabPage MakeTab(string title,
        params (string Heading, (string Label, Forms.Control Input)[] Rows)[] groups)
    {
        var table = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = groups.Sum(group => group.Rows.Length + 1),
            Padding = new Forms.Padding(5, 14, 4, 12)
        };
        table.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Absolute, title == "Оповещения" ? 128 : SettingsLabelWidth));
        table.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        int row = 0;
        foreach (var (heading, rows) in groups)
        {
            var groupHeading = new Forms.Label
            {
                Text = heading,
                AutoSize = true,
                Font = _headingFont,
                Margin = new Forms.Padding(0, row == 0 ? 0 : 10, 0, 4)
            };
            table.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
            table.Controls.Add(groupHeading, 0, row++);
            table.SetColumnSpan(groupHeading, 2);
            foreach (var (label, input) in rows)
            {
                table.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
                table.Controls.Add(new Forms.Label
                {
                    Text = label,
                    AutoSize = true,
                    Anchor = Forms.AnchorStyles.Left,
                    Margin = new Forms.Padding(8, 3, 6, 3)
                }, 0, row);
                input.AccessibleName ??= label;
                input.TabIndex = row;
                input.Margin = new Forms.Padding(0, 4, 0, 4);
                table.Controls.Add(input, 1, row++);
            }
        }

        var scroll = new Forms.Panel { Dock = Forms.DockStyle.Fill, AutoScroll = true, TabStop = false };
        scroll.Controls.Add(table);
        var page = new Forms.TabPage(title) { Font = _interfaceFont };
        page.Controls.Add(scroll);
        return page;
    }

    private static Forms.FlowLayoutPanel TimeRange(SettingsTimeInput start, SettingsTimeInput end,
        string period, Forms.Control? hint = null)
    {
        start.NameEditor($"Начало {period}");
        end.NameEditor($"Конец {period}");
        var controls = Inline(start, InlineLabel("до"), end);
        if (hint is not null)
            controls.Controls.Add(hint);
        return controls;
    }

    private static Forms.Label InlineLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = Forms.AnchorStyles.Left,
        Margin = new Forms.Padding(0, 3, 4, 3)
    };

    private static Forms.FlowLayoutPanel Inline(params Forms.Control[] controls)
    {
        var panel = new Forms.FlowLayoutPanel
        {
            Dock = Forms.DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
            TabStop = false
        };
        foreach (var control in controls)
        {
            var margin = control.Margin;
            control.Margin = new Forms.Padding(panel.Controls.Count == 0 ? 0 : margin.Left, 0, margin.Right, 0);
            panel.Controls.Add(control);
        }
        return panel;
    }

    private static SettingsChoice Choice<T>(params (string Label, T Value)[] options)
    {
        var choice = new SettingsChoice
        {
            DropDownStyle = Forms.ComboBoxStyle.DropDownList,
            Anchor = Forms.AnchorStyles.Left | Forms.AnchorStyles.Right
        };
        foreach (var (label, value) in options)
            choice.Items.Add(new Option<T>(label, value));
        return choice;
    }

    private static Forms.NumericUpDown Number(int minimum, int maximum) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Width = SettingsNumberWidth,
        TextAlign = Forms.HorizontalAlignment.Right,
        Anchor = Forms.AnchorStyles.Left
    };

    private static T Selected<T>(Forms.ComboBox choice) => ((Option<T>)choice.SelectedItem!).Value;

    private static void Select<T>(Forms.ComboBox choice, T value, IEqualityComparer<T>? comparer = null)
    {
        comparer ??= EqualityComparer<T>.Default;
        choice.SelectedItem = choice.Items.OfType<Option<T>>()
            .FirstOrDefault(option => comparer.Equals(option.Value, value)) ?? choice.Items[0];
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _soundPreview.Dispose();
            _resetMenu.Dispose();
            _settingsTabFont.Dispose();
            _selectedSettingsTabFont.Dispose();
            _headingFont.Dispose();
            _interfaceFont.Dispose();
            _versionFont.Dispose();
        }
    }

    private sealed record Option<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(2 * radius, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0)
            return path;

        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private enum SettingsButtonKind { Primary, Neutral, Text, Close }

    private sealed class SettingsButton : Forms.Button
    {
        private readonly SettingsButtonKind _kind;
        private bool _hot;
        private SettingsColors? _colors;

        public SettingsButton(string text, SettingsButtonKind kind, int minimumWidth)
        {
            _kind = kind;
            Text = text;
            AutoSize = true;
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink;
            MinimumSize = new Size(minimumWidth, kind == SettingsButtonKind.Close ? 34 : 36);
            Padding = kind == SettingsButtonKind.Close ? Forms.Padding.Empty : new Forms.Padding(10, 0, 10, 0);
            Anchor = Forms.AnchorStyles.Left;
            SetStyle(Forms.ControlStyles.OptimizedDoubleBuffer, true);
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public SettingsColors? Palette
        {
            get => _colors;
            set
            {
                _colors = value;
                Invalidate();
            }
        }

        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            if (Palette is not { } palette || Forms.SystemInformation.HighContrast)
            {
                base.OnPaint(e);
                return;
            }

            var graphics = e.Graphics;
            var surface = Parent?.BackColor ?? Color.White;
            graphics.Clear(surface);
            float scale = DeviceDpi / 96f;
            var bounds = new RectangleF(scale / 2, scale / 2, Width - scale, Height - scale);
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            bool primary = _kind == SettingsButtonKind.Primary;
            bool plain = _kind is SettingsButtonKind.Text or SettingsButtonKind.Close;
            bool active = Enabled && _hot;
            bool pressed = active && Capture && (MouseButtons & Forms.MouseButtons.Left) != 0;
            bool focused = Enabled && Focused && ShowFocusCues;
            var ink = primary && Enabled ? Ink : Enabled ? palette.Text : palette.Secondary;
            var fill = FillColor(palette, surface, active, pressed);
            var border = focused ? palette.Focus : !Enabled ? palette.Divider : primary ? fill : palette.Border;

            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = RoundedRectangle(bounds, 7 * scale))
            using (var brush = new SolidBrush(fill))
            using (var outline = new Pen(border, focused ? 1.5f * scale : scale))
            {
                graphics.FillPath(brush, shape);
                if (!plain || focused)
                    graphics.DrawPath(outline, shape);
            }

            if (_kind == SettingsButtonKind.Close)
            {
                float x = Width / 2f, y = Height / 2f, extent = 5 * scale;
                using var cross = new Pen(ink, 1.3f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                graphics.DrawLine(cross, x - extent, y - extent, x + extent, y + extent);
                graphics.DrawLine(cross, x - extent, y + extent, x + extent, y - extent);
                return;
            }

            var content = Rectangle.Inflate(ClientRectangle, -Padding.Left, 0);
            Forms.TextRenderer.DrawText(graphics, Text, Font, content, ink, Forms.TextFormatFlags.VerticalCenter |
                Forms.TextFormatFlags.EndEllipsis | Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding |
                Forms.TextFormatFlags.NoPrefix | (_kind == SettingsButtonKind.Text
                    ? Forms.TextFormatFlags.Left : Forms.TextFormatFlags.HorizontalCenter));
        }

        private Color FillColor(SettingsColors palette, Color surface, bool active, bool pressed)
        {
            if (_kind == SettingsButtonKind.Primary && Enabled)
            {
                if (pressed)
                    return Color.FromArgb(231, 175, 39);
                return active ? Color.FromArgb(249, 213, 105) : Accent;
            }
            if (!active)
                return surface;
            if (_kind == SettingsButtonKind.Close)
                return Color.FromArgb(252, 232, 232);
            return pressed ? palette.Selection : palette.Hover;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hot = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hot = false;
            Invalidate();
        }
    }

    private sealed class SettingsChoice : Forms.ComboBox
    {
        private const int WmPaint = 0x000F;
        private const int WmPrintClient = 0x0318;
        private SettingsColors? _colors;

        // The native combo handle must not be recreated while it is dispatching
        // CBN_SELCHANGE/CBN_CLOSEUP. Classic uses the system colors in the same owner draw control.
        public SettingsChoice() { DrawMode = Forms.DrawMode.OwnerDrawFixed; }

        public void ApplyPalette(SettingsColors? palette)
        {
            if (_colors == palette)
                return;

            _colors = palette;
            BackColor = palette?.Field ?? Color.Empty;
            ForeColor = palette?.Text ?? Color.Empty;
            Invalidate();
        }

        protected override void OnDrawItem(Forms.DrawItemEventArgs e)
        {
            bool closed = (e.State & Forms.DrawItemState.ComboBoxEdit) != 0;
            var palette = Forms.SystemInformation.HighContrast ? null : _colors;
            bool selected = (e.State & Forms.DrawItemState.Selected) != 0;
            bool custom = palette is not null && (closed || palette == DarkPalette);
            if (custom)
            {
                var color = Enabled ? !closed && selected ? palette!.Selection : palette!.Field : palette!.Surface;
                using var fill = new SolidBrush(color);
                e.Graphics.FillRectangle(fill, e.Bounds);
            }
            else
            {
                e.DrawBackground();
            }

            if (e.Index >= 0 && e.Index < Items.Count)
            {
                var ink = Enabled ? custom ? palette!.Text : e.ForeColor : palette?.Secondary ?? SystemColors.GrayText;
                var label = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(4), 0);
                Forms.TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, label, ink,
                    Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding |
                    Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.EndEllipsis);
            }

            if (!closed || ShowFocusCues)
                e.DrawFocusRectangle();
        }

        protected override void WndProc(ref Forms.Message message)
        {
            base.WndProc(ref message);
            if (_colors != DarkPalette || !IsHandleCreated || Forms.SystemInformation.HighContrast)
                return;

            if (message.Msg == WmPaint)
            {
                using var graphics = CreateGraphics();
                DrawDarkFrame(graphics);
            }
            else if (message.Msg == WmPrintClient && message.WParam != IntPtr.Zero)
            {
                using var graphics = Graphics.FromHdc(message.WParam);
                DrawDarkFrame(graphics);
            }
        }

        private void DrawDarkFrame(Graphics graphics)
        {
            var client = ClientRectangle;
            if (client.Width < 4 || client.Height < 4)
                return;

            var combo = new ComboBoxInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<ComboBoxInfo>() };
            if (!GetComboBoxInfo(Handle, ref combo))
                return;

            int buttonLeft = Math.Clamp(combo.Button.X, 1, client.Width - 2);
            using var button = new SolidBrush(DarkPalette.Hover);
            graphics.FillRectangle(button, buttonLeft, 1, client.Width - buttonLeft - 1, client.Height - 2);
            using var border = new Pen(Focused && ShowFocusCues ? DarkPalette.Focus : DarkPalette.Border);
            graphics.DrawRectangle(border, 0, 0, client.Width - 1, client.Height - 1);
            graphics.DrawLine(border, buttonLeft, 1, buttonLeft, client.Height - 2);
            int x = (buttonLeft + client.Width) / 2;
            int y = client.Height / 2;
            int width = LogicalToDeviceUnits(3);
            int height = LogicalToDeviceUnits(2);
            using var arrow = new Pen(Enabled ? DarkPalette.Text : DarkPalette.Secondary);
            graphics.DrawLines(arrow, [new Point(x - width, y - height), new Point(x, y + height),
                new Point(x + width, y - height)]);
        }
    }

    private sealed class SettingsTabs : Forms.TabControl
    {
        private SettingsColors? _colors;

        public void ApplyPalette(SettingsColors? palette)
        {
            _colors = palette;
            SetStyle(Forms.ControlStyles.UserPaint | Forms.ControlStyles.AllPaintingInWmPaint |
                Forms.ControlStyles.OptimizedDoubleBuffer, palette is not null);
            Invalidate();
        }

        protected override void OnPaintBackground(Forms.PaintEventArgs e)
        {
            if (_colors is { } palette)
                e.Graphics.Clear(palette.Surface);
            else
                base.OnPaintBackground(e);
        }

        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_colors is not { } palette || TabCount == 0)
                return;

            int y = GetTabRect(0).Bottom;
            using var divider = new Pen(palette.Divider);
            e.Graphics.DrawLine(divider, 0, y, ClientSize.Width, y);
            for (int index = 0; index < TabCount; index++)
            {
                bool selected = index == SelectedIndex;
                var state = selected ? Forms.DrawItemState.Selected : Forms.DrawItemState.None;
                if (selected && Focused && ShowFocusCues)
                    state |= Forms.DrawItemState.Focus;
                OnDrawItem(new Forms.DrawItemEventArgs(e.Graphics, Font, GetTabRect(index), index, state));
            }
        }
    }
}
