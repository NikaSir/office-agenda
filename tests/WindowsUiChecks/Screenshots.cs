using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OutlookAgenda;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

internal static partial class Program
{
    private static void CaptureScreenshots(string directory)
    {
        Directory.CreateDirectory(directory);
        CaptureCalendar(Path.Combine(directory, "Agenda-Calendar.png"));
    }

    private static void CaptureCalendar(string path)
    {
        var date = new DateTime(2026, 12, 10);
        var time = date.AddHours(11).AddMinutes(20);
        CalendarAppointment[] appointments =
        [
            new("all-day", "demo", "Срок согласования спецификации", "", date, date.AddDays(1), true, false),
            new("past", "demo", "Планёрка конструкторов", "Кабинет 305", date.AddHours(9),
                date.AddHours(10), false, false),
            new("current", "demo", "Согласование комплекта документов", "https://video.example.test/review",
                date.AddHours(11), date.AddHours(12), false, false) { CategoryColor = 0x287FC7 },
            new("upcoming", "demo", "Проверка чертежей", "Кабинет 305", date.AddHours(12).AddMinutes(15),
                date.AddHours(13), false, false) { CategoryColor = 0x75889E },
            new("overlap", "demo", "Расчёт узла", "", date.AddHours(12).AddMinutes(30),
                date.AddHours(13), false, false),
            new("afternoon", "demo", "Подготовка к выпуску", "", date.AddHours(14).AddMinutes(30),
                date.AddHours(15).AddMinutes(30), false, false)
        ];
        var timelineType = AgendaType("AgendaTimelineView");
        var actions = Activator.CreateInstance(AgendaType("MeetingCardActions"),
            (Func<CalendarAppointment, Task>)(_ => Task.CompletedTask),
            (Func<CalendarAppointment, Task>)(_ => Task.CompletedTask),
            (Action<Uri>)(_ => { }), (Action<bool>)(_ => { }))!;
        var workHours = AgendaType("AgendaWorkHours").GetProperty("Default")!.GetValue(null);
        var lunch = AgendaType("AgendaLunchBreak").GetProperty("Default")!.GetValue(null);
        var appearance = Enum.Parse(AgendaType("AgendaAppearance"), "NikaS");
        var timeline = Activator.CreateInstance(timelineType, date, date, actions, workHours, lunch, appearance,
            false)!;
        timelineType.GetMethod("Populate")!.Invoke(timeline, [appointments, ""]);
        timelineType.GetMethod("SetStatisticsAvailability")!.Invoke(timeline, [true, true]);
        timelineType.GetMethod("UpdateTime")!.Invoke(timeline, [time]);
        var day = (FrameworkElement)timelineType.GetProperty("Element")!.GetValue(timeline)!;

        var panel = CreateAgendaFixturePanel(day);
        var host = new Window
        {
            Title = "Расписание Outlook",
            Width = 320,
            Height = 704,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            FontFamily = new FontFamily("Segoe UI"),
            Content = panel,
            UseLayoutRounding = true,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        try
        {
            host.Show();
            timelineType.GetMethod("RestoreScroll")!.Invoke(timeline, [0.0]);
            SettleLayout(host);
            Check(FindCard(day, appointments[2].Subject).IsVisible, "Calendar screenshot has a rendered meeting");
            SaveWpfScreenshot(panel, path);
        }
        finally
        {
            host.Close();
        }
    }

    private static Border CreateAgendaFixturePanel(FrameworkElement content)
    {
        var palette = AgendaType("AgendaNikaSColors");
        const BindingFlags paletteField = BindingFlags.Static | BindingFlags.NonPublic;
        return new Border
        {
            Child = content,
            Padding = new Thickness(17, 12, 17, 14),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)palette.GetField("Border", paletteField)!.GetValue(null)!,
            Background = new SolidColorBrush((Color)palette.GetField("CanvasColor", paletteField)!.GetValue(null)!)
        };
    }

    private static void SaveWpfScreenshot(FrameworkElement element, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
            encoder.Save(stream);

        using var png = new Drawing.Bitmap(path);
        Check(HasPaintedContent(png), $"{Path.GetFileName(path)} contains painted content");
    }

    private static void CheckSettingsLayout()
    {
        Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.ThrowException);
        Forms.Application.EnableVisualStyles();
        var preferencesType = AgendaType("AgendaPreferences");
        var preferences = Activator.CreateInstance(preferencesType)!;
        var workHours = Enum.Parse(AgendaType("AgendaViewMode"), "WorkHours");
        preferencesType.GetProperty("ViewMode")!.SetValue(preferences, workHours);
        const string testMonitor = @"\\.\DISPLAY42";
        var monitorType = AgendaType("AgendaMonitor");
        var monitors = Array.CreateInstance(monitorType, 1);
        monitors.SetValue(Activator.CreateInstance(monitorType, testMonitor, "Проверочный монитор"), 0);
        using var settings = (Forms.Form)Activator.CreateInstance(AgendaType("AgendaSettingsDialog"),
            preferences, monitors)!;
        Check(settings.Text == "Настройки календаря", "Unified settings title");
        var tabs = DescendantControls(settings).OfType<Forms.TabControl>().Single();
        var panelTab = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Общие");
        tabs.SelectedTab = panelTab;
        settings.Show();
        settings.PerformLayout();
        CheckSettingsColorModes(settings, panelTab);
        CheckAppearanceSwitch(settings, panelTab);

        var version = DescendantControls(settings).OfType<Forms.Label>().Single(label =>
            label.Text.StartsWith("Версия ", StringComparison.Ordinal));
        var save = (Forms.Control)settings.AcceptButton!;
        var versionBounds = version.Parent!.RectangleToScreen(version.Bounds);
        var saveBounds = save.Parent!.RectangleToScreen(save.Bounds);
        Check(version.Visible && version.Text == SettingsVersionText() && version.PreferredSize.Width <= version.Width &&
            version.Parent == save.Parent && version.Top > 0 && versionBounds.Bottom <= saveBounds.Top && versionBounds.Left < saveBounds.Left,
            $"The Panel tab shows the full assembly version above its footer at {settings.DeviceDpi} DPI");

        using var tabFont = new Drawing.Font(tabs.Font, Drawing.FontStyle.Bold);
        for (int i = 0; i < tabs.TabCount; i++)
        {
            string title = tabs.TabPages[i].Text;
            int width = Forms.TextRenderer.MeasureText(title, tabFont).Width;
            Check(tabs.GetTabRect(i).Width >= width + tabs.LogicalToDeviceUnits(12),
                $"Settings tab '{title}' fits its full label with space on both sides");
        }
        var normalBounds = settings.Bounds;
        settings.Width = settings.MinimumSize.Width;
        settings.PerformLayout();
        Forms.Application.DoEvents();
        var tabBounds = Enumerable.Range(0, tabs.TabCount).Select(tabs.GetTabRect).ToArray();
        Check(tabBounds.All(bounds => tabs.ClientRectangle.Contains(bounds) &&
            Math.Abs(bounds.Y - tabBounds[0].Y) <= settings.LogicalToDeviceUnits(4)),
            "All five settings tabs remain accessible in one row at the minimum window width");
        settings.Bounds = normalBounds;
        settings.PerformLayout();
        var calendarTab = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Календарь");
        tabs.SelectedTab = calendarTab;
        Check(version.Visible, "The Calendar tab keeps the settings version visible");
        CheckSettingsTimeRangeAlignment(calendarTab);
        CheckSettingsScaleAndResize(settings, calendarTab);
        CheckTimeDraftSurvivesThemeChange(settings, tabs, panelTab, calendarTab);
        tabs.SelectedTab = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Ссылки ВКС");
        Check(version.Visible, "The Conference tab keeps the settings version visible");
        CheckConferenceSettings(tabs.SelectedTab);
        CheckSavedConferenceSettings(preferencesType, monitors);
        var alertsTab = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Оповещения");
        tabs.SelectedTab = alertsTab;
        Check(version.Visible, "The Alerts tab keeps the settings version visible");
        CheckReminderSettings(settings, alertsTab, testMonitor);
        tabs.SelectedTab = panelTab;
        Check(version.Visible, "Returning to the Panel tab restores the version label");
    }

    private static void CheckAppearanceSwitch(Forms.Form settings, Forms.TabPage panelTab)
    {
        var appearance = DescendantControls(panelTab).OfType<Forms.ComboBox>().Single(c => c.AccessibleName == "Оформление");
        var mode = ColorModeSelector(panelTab);
        var opacity = DescendantControls(panelTab).OfType<Forms.NumericUpDown>().Single(c => c.AccessibleName == "Непрозрачность фона");
        var previousOpacity = opacity.Value;
        opacity.Value = 65;
        Check(appearance.Items.Cast<object>().Select(x => x.ToString()).SequenceEqual(["Office Tools", "Классическое"]), "Unified appearance names");
        foreach (int color in new[] { 1, 2, 0 })
        {
            mode.SelectedIndex = color;
            Forms.Application.DoEvents();
            foreach (int index in new[] { 1, 0, 1, 0 })
            {
                var oldHandle = appearance.Handle;
                appearance.Focus();
                appearance.DroppedDown = true;
                appearance.SelectedIndex = index;
                Forms.Application.DoEvents();
                appearance.DroppedDown = false;
                Forms.Application.DoEvents();
                settings.PerformLayout();
                Check(settings.Visible && !settings.IsDisposed && appearance.Handle == oldHandle &&
                    opacity.Value == 65 && appearance.SelectedIndex == index, "Appearance switches safely, including dropdown and draft retention");
                var prefs = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
                Check(prefs.GetType().GetProperty("Appearance")!.GetValue(prefs)?.ToString() ==
                    (index == 0 ? "NikaS" : "Classic"), "Actual appearance selection is retained");
            }
        }
        mode.SelectedIndex = 1;
        Forms.Application.DoEvents();
        opacity.Value = previousOpacity;
    }

    private static void CheckSettingsColorModes(Forms.Form settings, Forms.TabPage panelTab)
    {
        var mode = ColorModeSelector(panelTab);
        Check(mode.Visible && mode.Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(
            ["Системная", "Светлая", "Тёмная"]) && mode.SelectedIndex == 0 && SelectedMode() == "System",
            "The Panel tab defaults to System and exposes the three color modes");

        mode.SelectedIndex = 1;
        Forms.Application.DoEvents();
        settings.PerformLayout();
        Check(SelectedMode() == "Light" && (Forms.SystemInformation.HighContrast ||
            settings.BackColor.ToArgb() == Drawing.Color.White.ToArgb()), "Selecting Light applies and retains Light mode");

        mode.SelectedIndex = 2;
        Forms.Application.DoEvents();
        settings.PerformLayout();
        Check(SelectedMode() == "Dark" && (Forms.SystemInformation.HighContrast ||
            settings.BackColor.ToArgb() == Drawing.Color.FromArgb(32, 38, 46).ToArgb()),
            "Selecting Dark applies and retains Dark mode");

        mode.SelectedIndex = 0;
        Forms.Application.DoEvents();
        Check(SelectedMode() == "System", "The System color mode can be restored after choosing an explicit theme");
        mode.SelectedIndex = 1;
        Forms.Application.DoEvents();
        settings.PerformLayout();

        string? SelectedMode()
        {
            var preferences = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
            return preferences.GetType().GetProperty("ColorMode")!.GetValue(preferences)?.ToString();
        }
    }

    private static void CheckTimeDraftSurvivesThemeChange(Forms.Form settings, Forms.TabControl tabs,
        Forms.TabPage panelTab, Forms.TabPage calendarTab)
    {
        if (Forms.SystemInformation.HighContrast)
            return; // Windows keeps its native time fields in High Contrast.

        const string fieldName = "Начало обеда";
        const string invalidDraft = "25:90";
        const string correction = "12:45";
        var expectedTime = new TimeOnly(12, 45);
        var mode = ColorModeSelector(panelTab);

        SelectTheme("Тёмная");
        var darkEditor = VisibleEditor() ?? throw new InvalidOperationException("The dark lunch start editor is missing.");
        var timeInput = darkEditor.Parent!.Parent!;
        var validate = timeInput.GetType().GetMethod("HasValidEntry")!;
        darkEditor.Select();
        darkEditor.Text = invalidDraft;
        Check(!HasValidEntry(), "Save validation detects an invalid time in Dark mode");

        SelectTheme("Светлая");
        var lightEditor = VisibleEditor();
        Check(lightEditor is { Enabled: true, Text: invalidDraft } && !HasValidEntry(),
            "Switching to Light keeps the invalid time visible and rejected by Save validation");

        lightEditor!.Select();
        lightEditor.Text = correction;
        Check(HasValidEntry() && LunchStart() == expectedTime,
            "Correcting the time in Light makes the setting valid and updates the value used by Save");
        SelectTheme("Тёмная");
        Check(VisibleEditor()?.Text == correction && HasValidEntry() && LunchStart() == expectedTime,
            "The corrected time remains valid after switching back to Dark");
        SelectTheme("Светлая");
        var nativeEditor = DescendantControls(calendarTab).OfType<Forms.DateTimePicker>().Single(editor =>
            editor.Visible && editor.AccessibleName == fieldName);
        Check(TimeOnly.FromDateTime(nativeEditor.Value) == expectedTime && LunchStart() == expectedTime,
            "Light restores the native time field with the corrected setting");

        bool HasValidEntry() => (bool)validate.Invoke(timeInput, null)!;

        Forms.MaskedTextBox? VisibleEditor() => DescendantControls(calendarTab).OfType<Forms.MaskedTextBox>()
            .SingleOrDefault(editor => editor.Visible && editor.AccessibleName == fieldName);

        void SelectTheme(string label)
        {
            tabs.SelectedTab = panelTab;
            mode.SelectedItem = mode.Items.Cast<object>().Single(item => item.ToString() == label);
            tabs.SelectedTab = calendarTab;
            settings.PerformLayout();
            Forms.Application.DoEvents();
        }

        TimeOnly LunchStart()
        {
            var preferences = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
            var lunch = preferences.GetType().GetProperty("LunchBreak")!.GetValue(preferences)!;
            return (TimeOnly)lunch.GetType().GetProperty("Start")!.GetValue(lunch)!;
        }
    }

    private static Forms.ComboBox ColorModeSelector(Forms.TabPage panelTab) =>
        DescendantControls(panelTab).OfType<Forms.ComboBox>().Single(control => control.AccessibleName == "Цветовой режим");

    private static void CheckConferenceSettings(Forms.TabPage page)
    {
        var controls = DescendantControls(page).ToArray();
        var list = controls.OfType<Forms.DataGridView>().Single(control => control.AccessibleName == "Домены ВКС");
        var input = controls.OfType<Forms.TextBox>().Single(control => control.AccessibleName == "Домен или ссылка ВКС");
        var add = controls.OfType<Forms.Button>().Single(button => button.Text == "Добавить");
        var remove = controls.OfType<Forms.Button>().Single(button => button.Text == "Удалить выбранный");
        string[] Domains() => list.Rows.Cast<Forms.DataGridViewRow>().Select(row => (string)row.Cells[0].Value!).ToArray();
        Check(list.Visible && list.Height >= list.ColumnHeadersHeight + list.RowTemplate.Height * 3 && list.Rows.Count == 6 &&
            Domains().Contains("meet.google.com") && Domains().Contains("meet.jit.si") &&
            list.Columns[0].ReadOnly && list.Columns[1].HeaderText == "Владелец ВКС" && !list.Columns[1].ReadOnly,
            "The conference table shows all six default domains and an editable owner column");
        list.CurrentCell = null;
        list.ClearSelection();
        Check(!add.Enabled && !remove.Enabled, "Conference actions are unavailable until there is text or a selection");
        var settings = page.FindForm()!;
        var tabs = DescendantControls(settings).OfType<Forms.TabControl>().Single();
        var launch = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Запуск ВКС");
        var launchControls = DescendantControls(launch).ToArray();
        Check(!controls.OfType<Forms.ComboBox>().Any() && !launchControls.OfType<Forms.DataGridView>().Any(control => control.AccessibleName == "Домены ВКС"),
            "Conference links and launch policy have separate controls");
        input.Text = "draft.example.org";
        tabs.SelectedTab = launch;
        var prefer = launchControls.OfType<Forms.ComboBox>().Single(control => control.AccessibleName == "Способ подключения: TrueConf");
        var jitsi = launchControls.OfType<Forms.ComboBox>().Single(control => control.AccessibleName == "Способ подключения: Jitsi Meet");
        var server = launchControls.OfType<Forms.TextBox>().Single(control => control.AccessibleName == "Сервер TrueConf");
        Check(prefer.Visible && server.Visible && server.Enabled, "TrueConf launch controls are visible on the conference tab");
        prefer.SelectedIndex = 1;
        Check(server.Enabled, "Browser mode still permits managing recognized server domains");
        prefer.SelectedIndex = 0;
        Check(server.Enabled && jitsi.Visible && jitsi.SelectedIndex == 0, "Jitsi defaults to automatic and TrueConf server is enabled again");
        jitsi.SelectedIndex = 1;
        var settingsValue = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
        Check(!(bool)settingsValue.GetType().GetProperty("PreferJitsi")!.GetValue(settingsValue)! &&
            (bool)settingsValue.GetType().GetProperty("PreferTrueConf")!.GetValue(settingsValue)!,
            "Jitsi browser mode is independent of TrueConf");
        tabs.SelectedTab = page;
        Check(input.Text == "draft.example.org" && jitsi.SelectedIndex == 1, "Switching tabs preserves unfinished domain and launch mode drafts");
        var binding = BindingFlags.Instance | BindingFlags.NonPublic;
        var defaults = Activator.CreateInstance(settingsValue.GetType())!;
        settings.GetType().GetMethod("LoadConferenceLaunch", binding)!.Invoke(settings, [defaults]);
        Check(input.Text == "draft.example.org" && jitsi.SelectedIndex == 0,
            "Resetting launch settings preserves the pending domain input");
        jitsi.SelectedIndex = 1;
        settings.GetType().GetMethod("LoadConferenceDomains", binding)!.Invoke(settings, [defaults]);
        Check(jitsi.SelectedIndex == 1 && string.IsNullOrEmpty(input.Text),
            "Resetting link settings preserves launch mode");
        jitsi.SelectedIndex = 0;
        input.Clear();
        tabs.SelectedTab = launch;
        var endpointList = launchControls.OfType<Forms.ListBox>().Single(control => control.AccessibleName == "Серверы TrueConf");
        var org = launchControls.OfType<Forms.TextBox>().Single(control => control.AccessibleName == "Организация TrueConf");
        var shortLinks = launchControls.OfType<Forms.CheckBox>().Single(control => control.Text.StartsWith("Короткие ссылки"));
        var apply = launchControls.OfType<Forms.Button>().Single(button => button.Text == "Добавить");
        var newServer = launchControls.OfType<Forms.Button>().Single(button => button.Text == "Новая запись");
        var deleteServer = launchControls.OfType<Forms.Button>().Single(button => button.Text == "Удалить");
        // At both ordinary and enlarged sizes the server list remains compact and
        // the editors have distinct aligned rows, rather than touching borders.
        void CheckServerEditorLayout()
        {
            Forms.Application.DoEvents();
            var organizationBounds = org.RectangleToScreen(org.ClientRectangle);
            var serverBounds = server.RectangleToScreen(server.ClientRectangle);
            var providerBounds = prefer.RectangleToScreen(prefer.ClientRectangle);
            var jitsiBounds = jitsi.RectangleToScreen(jitsi.ClientRectangle);
            Check(endpointList.Height <= endpointList.ItemHeight * 10,
                "The TrueConf list does not consume all available vertical space");
            Check(organizationBounds.Left == serverBounds.Left && organizationBounds.Right == serverBounds.Right &&
                serverBounds.Top - organizationBounds.Bottom >= 4,
                "TrueConf editor fields align and have visible spacing");
            Check(jitsiBounds.Top - providerBounds.Bottom >= 4,
                "Provider controls have distinct rows");
        }
        CheckServerEditorLayout();
        var originalSize = settings.Size;
        settings.Size = new Drawing.Size(originalSize.Width + 120, originalSize.Height + 150);
        CheckServerEditorLayout();
        settings.Size = originalSize;
        Forms.Application.DoEvents();
        org.Text = "Организация A"; server.Text = "first.example.org"; shortLinks.Checked = true;
        apply.PerformClick();
        newServer.PerformClick();
        org.Text = "Организация B"; server.Text = "second.example.org";
        apply.PerformClick();
        Check(endpointList.Items.Count == 2 && !shortLinks.Checked, "Two organizations maintain independent server entries and short-link settings");
        endpointList.SelectedIndex = 0;
        Check(server.Text == "first.example.org" && org.Text == "Организация A" && shortLinks.Checked, "Selected server restores organization and policy");
        endpointList.SelectedIndex = 1;
        Check(server.Text == "second.example.org" && org.Text == "Организация B" && !shortLinks.Checked, "Second server does not inherit the first policy");
        server.Text = "first.example.org";
        apply.PerformClick();
        Check(endpointList.Items.Count == 2 && endpointList.SelectedIndex == 1, "Duplicate domain cannot replace another server");
        server.Text = "second.example.org";
        org.Text = "Организация C";
        apply.PerformClick();
        Check(endpointList.Items[1]!.ToString()!.Contains("Организация C"), "Editing updates only the selected organization");
        deleteServer.PerformClick();
        Check(endpointList.Items.Count == 1 && endpointList.Items[0]!.ToString()!.Contains("first.example.org"), "Removing one organization leaves the other server intact");
        deleteServer.PerformClick();
        Check(endpointList.Items.Count == 0, "All servers can be explicitly removed");
        tabs.SelectedTab = page;

        var viewport = controls.OfType<Forms.Panel>().Single(panel => panel.AutoScroll);
        viewport.ScrollControlIntoView(input);
        Forms.Application.DoEvents();
        Check(viewport.RectangleToScreen(viewport.ClientRectangle).Contains(input.RectangleToScreen(input.ClientRectangle)),
            "Conference domain input scrolls fully into view");
        viewport.ScrollControlIntoView(list);
        Forms.Application.DoEvents();
        Check(viewport.RectangleToScreen(viewport.ClientRectangle).IntersectsWith(list.RectangleToScreen(list.ClientRectangle)),
            "Conference domain list remains reachable in the normal settings window");

        input.Text = "https://Video.Example.org:443/rooms/123";
        add.PerformClick();
        Check(list.Rows.Count == 7 && Equals(list.CurrentRow?.Cells[0].Value, "video.example.org"),
            "Adding a meeting URL selects only its normalized domain");
        list.CurrentCell = list.Rows[6].Cells[1];
        list.Select();
        Check(list.BeginEdit(true), "The owner cell supports keyboard editing");
        ((Forms.TextBox)list.EditingControl!).Text = "Example partner";
        Check(list.EndEdit(), "Owner editing commits to the dialog draft");
        tabs.SelectedTab = launch;
        tabs.SelectedTab = page;
        Check(Equals(list.Rows[6].Cells[1].Value, "Example partner"), "The owner draft survives tab switching");
        var namedDraft = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
        Array owners = (Array)namedDraft.GetType().GetProperty("ConferenceOwners")!.GetValue(namedDraft)!;
        Check(owners.Length == 1 && Equals(owners.GetValue(0)!.GetType().GetProperty("Owner")!.GetValue(owners.GetValue(0)), "Example partner"),
            "The domain owner is read from the table into preferences");
        list.CurrentCell = list.Rows[6].Cells[1];
        list.Rows[6].Selected = true;
        remove.PerformClick();
        Check(list.Rows.Count == 6 && !Domains().Contains("video.example.org") &&
            ((Array)namedDraft.GetType().GetProperty("ConferenceOwners")!.GetValue(settings.GetType().GetProperty("Preferences")!.GetValue(settings))!).Length == 0,
            "Removing a domain also removes its owner");
    }

    private static void CheckSavedConferenceSettings(Type preferencesType, Array monitors)
    {
        const string workplaceDomain = "trueconf.meetings.example";
        var conferenceDomains = preferencesType.GetProperty("ConferenceDomains")!;
        string[][] configuredLists = [["video.example.org", "tc.meetings.example"], []];
        foreach (var configuredDomains in configuredLists)
        {
            var savedPreferences = Activator.CreateInstance(preferencesType)!;
            conferenceDomains.SetValue(savedPreferences, configuredDomains);
            using var settings = (Forms.Form)Activator.CreateInstance(AgendaType("AgendaSettingsDialog"),
                savedPreferences, monitors)!;
            var tabs = DescendantControls(settings).OfType<Forms.TabControl>().Single();
            var conferenceTab = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Ссылки ВКС");
            tabs.SelectedTab = conferenceTab;
            settings.Show();
            settings.PerformLayout();

            var controls = DescendantControls(conferenceTab).ToArray();
            var input = controls.OfType<Forms.TextBox>().Single(control => control.AccessibleName == "Домен или ссылка ВКС");
            var add = controls.OfType<Forms.Button>().Single(button => button.Text == "Добавить");
            var list = controls.OfType<Forms.DataGridView>().Single();
            var dialogPreferences = settings.GetType().GetProperty("Preferences")!;
            string[] ReadDomains(object preferences) => (string[])conferenceDomains.GetValue(preferences)!;
            string[] DraftDomains() => ReadDomains(dialogPreferences.GetValue(settings)!);

            Check(DraftDomains().SequenceEqual(configuredDomains),
                $"A saved list with {configuredDomains.Length} domains preserves the configured domains");
            var launchTab = tabs.TabPages.Cast<Forms.TabPage>().Single(tab => tab.Text == "Запуск ВКС");
            tabs.SelectedTab = launchTab;
            var server = DescendantControls(launchTab).OfType<Forms.TextBox>().Single(control => control.AccessibleName == "Сервер TrueConf");
            server.Text = workplaceDomain;
            tabs.SelectedTab = conferenceTab;
            input.Text = workplaceDomain;
            add.PerformClick();
            Check(Equals(list.CurrentRow?.Cells[0].Value, workplaceDomain) &&
                DraftDomains().SequenceEqual(configuredDomains.Append(workplaceDomain)),
                "Using the custom domain selects the new draft entry and keeps all previously saved domains");

            list.CurrentCell = list.CurrentRow!.Cells[1];
            list.CurrentCell.Value = "Example organization";
            if (configuredDomains.Length == 0)
            {
                settings.CancelButton!.PerformClick();
                Check(settings.DialogResult == Forms.DialogResult.Cancel && ReadDomains(savedPreferences).Length == 0 &&
                    ((Array)preferencesType.GetProperty("ConferenceOwners")!.GetValue(savedPreferences)!).Length == 0,
                    "Cancelling after the custom domain keeps an explicitly empty saved list");
            }
            else
            {
                list.Rows[0].Cells[1].Value = "Saved owner";
                settings.AcceptButton!.PerformClick();
                var savedDraft = dialogPreferences.GetValue(settings)!;
                Array savedOwners = (Array)preferencesType.GetProperty("ConferenceOwners")!.GetValue(savedDraft)!;
                Check(savedOwners.Cast<object>().Any(owner => Equals(owner.GetType().GetProperty("Owner")!.GetValue(owner), "Saved owner")),
                    "Saving retains the ordinary domain owner");
                Check(settings.DialogResult == Forms.DialogResult.OK &&
                    DraftDomains().SequenceEqual(configuredDomains.Append(workplaceDomain)) &&
                    Equals(preferencesType.GetProperty("TrueConfServer")!.GetValue(dialogPreferences.GetValue(settings)), workplaceDomain),
                    "Saving an accepted custom domain retains the native server and domain list");
            }
        }
    }

    private static void CheckSettingsTimeRangeAlignment(Forms.TabPage calendarTab)
    {
        var timeFields = DescendantControls(calendarTab).OfType<Forms.DateTimePicker>().ToArray();
        var workStart = FieldBounds("Начало рабочего дня");
        var workEnd = FieldBounds("Конец рабочего дня");
        var lunchStart = FieldBounds("Начало обеда");
        var lunchEnd = FieldBounds("Конец обеда");

        Check(Math.Abs(workStart.Left - lunchStart.Left) <= 1 && Math.Abs(workEnd.Right - lunchEnd.Right) <= 1,
            "Working hours and lunch align at both outer edges " +
            $"(work {workStart.Left}–{workEnd.Right}, lunch {lunchStart.Left}–{lunchEnd.Right})");

        Drawing.Rectangle FieldBounds(string name)
        {
            var field = timeFields.Single(field => field.Visible && field.AccessibleName == name);
            return field.Parent!.RectangleToScreen(field.Bounds);
        }
    }

    private static IEnumerable<Forms.Control> DescendantControls(Forms.Control parent)
    {
        foreach (Forms.Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in DescendantControls(child))
                yield return nested;
        }
    }

    private static bool HasPaintedContent(Drawing.Bitmap bitmap, bool darkMode = false)
    {
        int light = 0;
        int dark = 0;
        for (var y = 16; y < bitmap.Height - 16; y += 3)
        for (var x = 16; x < bitmap.Width - 16; x += 3)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.A == 0)
                continue;
            if (pixel.R > 200 && pixel.G > 200 && pixel.B > 200)
                light++;
            if (pixel.R < 140 && pixel.G < 140 && pixel.B < 140)
                dark++;
        }
        return light > (darkMode ? 18 : 50) && dark > 16;
    }

    private static Type AgendaType(string name) => typeof(CalendarAppointment).Assembly.GetType($"OutlookAgenda.{name}",
        throwOnError: true)!;

    private static string SettingsVersionText()
    {
        var release = typeof(CalendarAppointment).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+', 2)[0];
        return $"Версия {release}";
    }
}
