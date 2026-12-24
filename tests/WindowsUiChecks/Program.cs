using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using OutlookAgenda;
using DrawingColor = System.Drawing.Color;
using DrawingIcon = System.Drawing.Icon;
using DrawingSize = System.Drawing.Size;

internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--capture-published-settings", var executable, var directory])
        {
            CapturePublishedSettings(executable, directory);
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window
        {
            Width = 376,
            Height = 280,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Opacity = 0
        };
        try
        {
            var screenshotDirectory = Environment.GetEnvironmentVariable("AGENDA_UI_SCREENSHOTS");
            RunChecks(window, screenshotDirectory);
            CheckSettingsLayout();
            CheckTrayIconPixels();
            CheckMeetingReminderWindow();
            CheckReminderStackSchedule();
            CheckMainTimelineReflow();
            if (screenshotDirectory is { Length: > 0 })
                CaptureScreenshots(screenshotDirectory);
        }
        finally
        {
            window.Close();
            application.Shutdown();
        }
    }

    private static void CheckTrayIconPixels()
    {
        var assembly = typeof(CalendarAppointment).Assembly;
        var create = assembly.GetType("OutlookAgenda.TrayCalendarIcon", true)!.GetMethod("Create")!;
        var status = assembly.GetType("OutlookAgenda.TrayMeetingStatus", true)!;
        DrawingIcon Draw(int size, DrawingColor ink, string state, bool highContrast = false) =>
            (DrawingIcon)create.Invoke(null, [new DrawingSize(size, size), ink, Enum.Parse(status, state), highContrast])!;

        using (var neutral = Draw(16, DrawingColor.White, "Unknown"))
        using (var bitmap = neutral.ToBitmap())
        {
            int white = DrawingColor.White.ToArgb();
            int outlineWidth = Enumerable.Range(0, 16).Count(x => bitmap.GetPixel(x, 15).ToArgb() == white);
            Check(outlineWidth == 15 && bitmap.GetPixel(0, 0).A == 0 &&
                bitmap.GetPixel(1, 10).ToArgb() == white && bitmap.GetPixel(2, 10).A == 0 &&
                bitmap.GetPixel(8, 2).A == 0 && bitmap.GetPixel(8, 3).ToArgb() == white && bitmap.GetPixel(8, 4).A == 0,
                "16-pixel tray calendar has a 15-pixel outline with exact one-pixel strokes");
        }

        var palettes = new[]
        {
            (Foreground: DrawingColor.Black, Background: DrawingColor.FromArgb(245, 245, 245)),
            (Foreground: DrawingColor.White, Background: DrawingColor.FromArgb(32, 33, 36))
        };
        var contrastInk = DrawingColor.FromArgb(43, 229, 242);
        var states = new[] { "Busy", "Upcoming", "Free" };
        foreach (int size in new[] { 16, 20, 24, 32 })
        {
            foreach (var (foreground, background) in palettes)
            {
                using var neutral = Draw(size, foreground, "Unknown");
                using var outline = neutral.ToBitmap();
                Check(outline.Size == new DrawingSize(size, size) && HasFullGlyph(outline, outline, foreground),
                    $"An unknown calendar status keeps the neutral {size}-pixel glyph for {foreground.Name} foreground");
                foreach (string state in states)
                {
                    using var icon = Draw(size, foreground, state);
                    using var painted = icon.ToBitmap();
                    var applied = painted.GetPixel(size / 2, size - 1);
                    bool expectedHue = state switch
                    {
                        "Busy" => applied.R > applied.G && applied.R > applied.B && applied.B > applied.G,
                        "Upcoming" => applied.R > applied.G && applied.G > applied.B,
                        _ => applied.G > applied.R && applied.G > applied.B
                    };
                    Check(expectedHue && HasFullGlyph(outline, painted, applied) && ContrastRatio(applied, background) >= 4.5,
                        $"{state} colors the complete {size}-pixel tray calendar for {foreground.Name} foreground with sufficient contrast");
                }
            }

            using var unknown = Draw(size, contrastInk, "Unknown", highContrast: true);
            using var outlineMask = unknown.ToBitmap();
            foreach (string state in states)
            {
                using var icon = Draw(size, contrastInk, state, highContrast: true);
                using var painted = icon.ToBitmap();
                Check(HasFullGlyph(outlineMask, painted, contrastInk),
                    $"{state} retains the Windows high contrast foreground at {size} pixels");
            }
        }

        var trayType = assembly.GetType("OutlookAgenda.AgendaTray", true)!;
        var dayType = assembly.GetType("OutlookAgenda.CalendarDay", true)!;
        var update = trayType.GetMethod("UpdateMeetingStatus", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var notifyField = trayType.GetField("_notifyIcon", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var iconField = trayType.GetField("_icon", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Func<(DateTime? CompleteReadAt, bool HasData, string? Message, string? Details)> info = () => (null, false, null, null);
        Action noop = () => { };
        using (var tray = (IDisposable)Activator.CreateInstance(trayType, Dispatcher.CurrentDispatcher, info, noop, noop, noop, noop)!)
        {
            var notify = (System.Windows.Forms.NotifyIcon)notifyField.GetValue(tray)!;
            Check(notify.Text == "Данные календаря недоступны", "Initial tray tooltip is neutral and contains no program name");
            var now = DateTime.Now.Date.AddHours(10);
            var utc = now.ToUniversalTime();
            CalendarAppointment appointment = new("test", "store", "Meeting", "", utc.AddMinutes(8), utc.AddMinutes(20), false, false);
            object Day(CalendarAppointment[] appts) => Activator.CreateInstance(dayType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                [appts, utc, utc, false], CultureInfo.InvariantCulture)!;
            var day = Day([appointment]);
            update.Invoke(tray, [day, null, now]);
            var before = iconField.GetValue(tray);
            Check(notify.Text == "До встречи 8 мин", "Actual tray tooltip shows countdown");
            update.Invoke(tray, [day, null, now.AddMinutes(1)]);
            Check(notify.Text == "До встречи 7 мин" && ReferenceEquals(before, iconField.GetValue(tray)),
                "Countdown changes without recreating the tray icon");
            update.Invoke(tray, [day, null, now.AddMinutes(8)]);
            Check(notify.Text == "Идёт встреча · до " + now.AddMinutes(20).ToString("HH:mm", CultureInfo.InvariantCulture)
                && !ReferenceEquals(before, iconField.GetValue(tray)), "Busy tooltip and icon transition together");
            update.Invoke(tray, [Day([]), null, now.AddMinutes(20)]);
            Check(notify.Text == "Сейчас свободно", "Free tray tooltip contains only status");
            update.Invoke(tray, [null, null, now.AddMinutes(21)]);
            Check(notify.Text == "Данные календаря недоступны", "Missing calendar data clears tooltip status");
        }

        static bool HasFullGlyph(System.Drawing.Bitmap outline, System.Drawing.Bitmap painted, DrawingColor ink)
        {
            if (painted.Size != outline.Size || ink.A != 255)
                return false;

            for (int y = 0; y < outline.Height; y++)
            for (int x = 0; x < outline.Width; x++)
            {
                var pixel = painted.GetPixel(x, y);
                if (outline.GetPixel(x, y).A == 0 ? pixel.A != 0 : pixel.ToArgb() != ink.ToArgb())
                    return false;
            }
            return true;
        }

        static double ContrastRatio(DrawingColor first, DrawingColor second)
        {
            static double Linear(byte value)
            {
                double normalized = value / 255.0;
                return normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4);
            }

            static double Luminance(DrawingColor color) =>
                0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
            double a = Luminance(first), b = Luminance(second);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }
    }

    private static void RunChecks(Window window, string? screenshotDirectory)
    {
        var assembly = typeof(CalendarAppointment).Assembly;
        var actionsType = assembly.GetType("OutlookAgenda.MeetingCardActions", throwOnError: true)!;
        var timelineType = assembly.GetType("OutlookAgenda.AgendaTimelineView", throwOnError: true)!;
        var workHoursType = assembly.GetType("OutlookAgenda.AgendaWorkHours", throwOnError: true)!;
        var workHours = workHoursType.GetProperty("Default")!.GetValue(null);
        var appearanceType = assembly.GetType("OutlookAgenda.AgendaAppearance", throwOnError: true)!;
        var classicAppearance = Enum.Parse(appearanceType, "Classic");
        var nikasAppearance = Enum.Parse(appearanceType, "NikaS");
        var lunchBreakType = assembly.GetType("OutlookAgenda.AgendaLunchBreak", throwOnError: true)!;
        var lunchBreak = lunchBreakType.GetProperty("Default")!.GetValue(null);
        Uri? openedLink = null;
        var actions = Activator.CreateInstance(actionsType,
            (Func<CalendarAppointment, Task>)(_ => Task.CompletedTask),
            (Func<CalendarAppointment, Task>)(_ => Task.CompletedTask),
            (Action<Uri>)(link => openedLink = link),
            (Action<bool>)(_ => { }))!;

        string? conferenceOwner = null;
        actionsType.GetProperty("ConferenceLabel", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(actions,
            (Func<Uri, string>)(address => address.IdnHost == "video.example.test" && conferenceOwner is not null
                ? $"Открыть ВКС с {conferenceOwner}" : "Открыть ВКС"));
        var date = new DateTime(2026, 1, 13);
        var timeline = Activator.CreateInstance(timelineType, date, date.AddDays(-1), actions, workHours, lunchBreak,
            classicAppearance, false)!;
        var day = (FrameworkElement)timelineType.GetProperty("Element")!.GetValue(timeline)!;
        var dayHeader = (FrameworkElement)timelineType.GetProperty("DayHeader")!.GetValue(timeline)!;
        var populate = timelineType.GetMethod("Populate")!;
        var statisticsAvailability = timelineType.GetMethod("SetStatisticsAvailability")!;
        CalendarAppointment[] appointments =
        [
            new("all-1", "calendar", "All-day item 1", "", date, date.AddDays(1), true, false),
            new("all-2", "calendar", "All-day item 2", "", date, date.AddDays(1), true, false),
            new("all-3", "calendar", "All-day item 3", "", date, date.AddDays(1), true, false),
            new("short", "calendar", "Short meeting", "https://video.example.test/meeting", date.AddHours(9),
                date.AddHours(9).AddMinutes(15), false, false),
            new("long", "calendar", "Long meeting", "", date.AddHours(10), date.AddHours(11), false, false),
            new("late", "calendar", "Outside working hours", "", date.AddHours(20), date.AddHours(21), false, false)
        ];
        populate.Invoke(timeline, [appointments, ""]);
        statisticsAvailability.Invoke(timeline, [true, true]);
        timelineType.GetMethod("UpdateTime")!.Invoke(timeline, [date.AddHours(10)]);

        // The panel has three equally sized days separated by 10 DIP, with its normal insets.
        var grid = new Grid { UseLayoutRounding = true };
        for (var index = 0; index < 5; index++)
        {
            grid.RowDefinitions.Add(new RowDefinition
            {
                Height = index % 2 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(10)
            });
        }
        grid.Children.Add(day);
        var warning = new TextBlock
        {
            Text = "Данные актуальны не для всех дней",
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(7, 4, 7, 4),
            FontSize = 12
        };
        var panel = new DockPanel { Margin = new Thickness(17, 12, 17, 14) };
        DockPanel.SetDock(warning, Dock.Bottom);
        panel.Children.Add(warning);
        panel.Children.Add(grid);
        window.Content = new Border { BorderThickness = new Thickness(1), Child = panel };
        window.Show();
        SettleLayout(window);

        var timelineScroll = Descendants<ScrollViewer>(day).Single(view =>
            AutomationProperties.GetName(view).EndsWith("рабочее время", StringComparison.Ordinal));
        var allDayScroll = Descendants<ScrollViewer>(day).Single(view =>
            AutomationProperties.GetName(view).EndsWith("события на весь день", StringComparison.Ordinal));

        Check(day.ActualHeight is > 0 and < 85 && timelineScroll.IsVisible && timelineScroll.ViewportHeight >= 18 &&
            timelineScroll.ScrollableHeight > 0,
            $"Compact three-row panel keeps a readable timed scale ({timelineScroll.ViewportHeight:F1} DIP)");
        Check(allDayScroll.IsVisible && allDayScroll.ViewportHeight >= 18 && allDayScroll.ScrollableHeight > 0,
            $"All-day cards remain independently scrollable and readable ({allDayScroll.ViewportHeight:F1} DIP)");

        const string expectedStatistics = "Всего 3. Осталось 2. Конфликты 0.";
        var compactStatistics = Descendants<TextBlock>(dayHeader).Single(block =>
            AutomationProperties.GetAutomationId(block) == "AgendaDayStatisticsCompact");
        Check(compactStatistics.IsVisible && AutomationProperties.GetName(compactStatistics) == expectedStatistics,
            "Compact header exposes totals without taking a timeline row");
        Check(HasOpaqueBackground(dayHeader) && day is Panel { Background: null },
            "The timeline header is opaque while the day body keeps its existing transparency");

        const string outsideHoursNotice = "Есть встречи вне рабочего времени";
        var notice = Descendants<TextBlock>(dayHeader).Single(block =>
            AutomationProperties.GetName(block) == outsideHoursNotice);
        Check(notice.IsVisible && Equals(notice.ToolTip, outsideHoursNotice) && !HasVisibleInlineNotice(day),
            "The compact header explains that some meetings are outside working hours");

        warning.Visibility = Visibility.Visible;
        SettleLayout(window);
        Check(timelineScroll.ViewportHeight >= 17 && allDayScroll.ViewportHeight >= 17,
            $"The calendar warning leaves both sections usable ({timelineScroll.ViewportHeight:F1}, {allDayScroll.ViewportHeight:F1} DIP)");

        window.Height = 704;
        SettleLayout(window);
        Check(!notice.IsVisible && HasVisibleInlineNotice(day), "The taller panel restores the full inline notice");
        CheckTimelineGridlineEnds(timelineScroll, FindCard(day, "Long meeting"));
        var fullStatistics = Descendants<TextBlock>(dayHeader).Single(block =>
            AutomationProperties.GetAutomationId(block) == "AgendaDayStatistics");
        Check(fullStatistics.IsVisible && !compactStatistics.IsVisible &&
            AutomationProperties.GetName(fullStatistics) == expectedStatistics,
            "A taller panel shows the full statistics inside the opaque header below the date");
        statisticsAvailability.Invoke(timeline, [true, false]);
        Check(fullStatistics.Text.Contains('≈'), "Incomplete statistics are labelled as estimates");
        statisticsAvailability.Invoke(timeline, [true, true]);
        warning.Visibility = Visibility.Collapsed;
        window.Height = 280;
        SettleLayout(window);

        var shortCard = FindCard(day, "Short meeting");
        var longCard = FindCard(day, "Long meeting");
        Check(!Descendants<TextBlock>(shortCard).Any(line => line.Inlines.OfType<Hyperlink>().Any()),
            "A 15-minute card keeps the conference action in its menu");
        Check(shortCard.ContextMenu.Items.Count == 0 && ReferenceEquals(shortCard.ContextMenu, longCard.ContextMenu),
            "Meeting cards begin with a shared empty menu placeholder");

        // This is the routed event WPF sends for either keyboard or mouse menu invocation.
        var openingEvent = (RoutedEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs),
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, args: [shortCard, true], culture: null)!;
        shortCard.RaiseEvent(openingEvent);
        var menu = shortCard.ContextMenu;
        var join = menu.Items.OfType<MenuItem>().Single(item =>
            item.Header is string title && title.StartsWith("Открыть ВКС", StringComparison.Ordinal));
        Check(Equals(join.Header, "Открыть ВКС (video.example.test)") && join.IsEnabled &&
            longCard.ContextMenu.Items.Count == 0,
            "Opening the short meeting's menu builds its commands and displays the conference domain");
        join.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, join));
        Check(openedLink?.AbsoluteUri == appointments[3].Location, "The conference menu command sends the correct URL");
        conferenceOwner = "Example partner";
        timelineType.GetMethod("RefreshConferenceLabels")!.Invoke(timeline, null);
        Check(Equals(join.Header, "Открыть ВКС с Example partner"), "An existing short-card menu updates its owner");
        conferenceOwner = null;
        timelineType.GetMethod("RefreshConferenceLabels")!.Invoke(timeline, null);

        appointments[4] = appointments[4] with { Subject = "Updated meeting" };
        populate.Invoke(timeline, [appointments, ""]);
        SettleLayout(window);
        Check(ReferenceEquals(FindCard(day, "Short meeting"), shortCard) && ReferenceEquals(shortCard.ContextMenu, menu) &&
            !ReferenceEquals(FindCard(day, "Updated meeting"), longCard),
            "A timeline refresh reuses an unchanged card and updates a changed card");

        var listType = assembly.GetType("OutlookAgenda.AgendaDayView", throwOnError: true)!;
        var list = Activator.CreateInstance(listType, date, date.AddDays(-1), actions)!;
        var listHeader = (FrameworkElement)listType.GetProperty("DayHeader")!.GetValue(list)!;
        var listBody = (FrameworkElement)listType.GetProperty("Element")!.GetValue(list)!;
        Check(HasOpaqueBackground(listHeader) && listBody is Panel { Background: null } &&
            Descendants<TextBlock>(listHeader).Any(block =>
                AutomationProperties.GetAutomationId(block) == "AgendaDayStatistics"),
            "The list header also contains the statistics on an opaque background");

        var listAppointments = Enumerable.Range(1, 25).Select(index => new CalendarAppointment(
            $"list-{index}", "calendar", $"List item {index}", "", date, date.AddDays(1), true, false)).ToArray();
        var populateList = listType.GetMethod("Populate")!;
        populateList.Invoke(list, [listAppointments, ""]);
        window.Content = listBody;
        SettleLayout(window);
        const double savedOffset = 120;
        var listViewport = Descendants<ScrollViewer>(listBody).Single();
        Check(listViewport.VerticalOffset == 0 && listViewport.ScrollableHeight > savedOffset,
            "The meeting list begins at the top and can restore a nonzero offset");

        listType.GetMethod("RestoreScroll")!.Invoke(list, [savedOffset]);
        listAppointments[0] = listAppointments[0] with { Subject = "Refreshed item" };
        populateList.Invoke(list, [listAppointments, ""]);
        SettleLayout(window);
        Check(Math.Abs(listViewport.VerticalOffset - savedOffset) <= 1,
            "A meeting list refresh before layout preserves the queued viewport restoration");

        openedLink = null;
        var nikas = Activator.CreateInstance(timelineType, date, date, actions, workHours, lunchBreak,
            nikasAppearance, false)!;
        var nikasDay = (FrameworkElement)timelineType.GetProperty("Element")!.GetValue(nikas)!;
        var nikasHeader = (Border)timelineType.GetProperty("DayHeader")!.GetValue(nikas)!;
        const string meetingUrl = "https://video.example.test/current";
        const string nextMeetingUrl = "https://video.example.test/next";
        CalendarAppointment[] nikasAppointments =
        [
            new("all-day", "calendar", "All-day item", "", date, date.AddDays(1), true, false),
            new("past", "calendar", "Past meeting", "", date.AddHours(9), date.AddHours(10), false, false)
                { CategoryColor = 0xD05A43 },
            new("active", "calendar", "Active meeting", meetingUrl, date.AddHours(11), date.AddHours(12), false, false)
                { CategoryColor = 0x287FC7 },
            new("upcoming", "calendar", "Upcoming meeting", "ВКС: " + nextMeetingUrl,
                date.AddHours(12).AddMinutes(30), date.AddHours(13), false, false),
            new("late", "calendar", "Evening meeting", "", date.AddHours(20), date.AddHours(21), false, false)
        ];
        populate.Invoke(nikas, [nikasAppointments, ""]);
        statisticsAvailability.Invoke(nikas, [true, true]);
        var updateTime = timelineType.GetMethod("UpdateTime")!;
        updateTime.Invoke(nikas, [date.AddHours(11).AddMinutes(30)]);
        window.Height = 704;
        window.Content = nikasDay;
        SettleLayout(window);

        Check(HasOpaqueBackground(nikasHeader) && ((SolidColorBrush)nikasHeader.Background).Color == Colors.White &&
            Descendants<TextBlock>(nikasHeader).Any(text => text.IsVisible && text.Text == "Вторник, 13 января"),
            "The NikaS timeline uses an opaque white weekday and date header");
        var standardStatistics = Descendants<TextBlock>(nikasDay).Single(block =>
            AutomationProperties.GetAutomationId(block) == "AgendaDayStatistics");
        var narrowStatistics = Descendants<TextBlock>(nikasHeader).Single(block =>
            AutomationProperties.GetAutomationId(block) == "AgendaDayStatisticsCompact");
        var statisticsDescription = AutomationProperties.GetName(standardStatistics);
        var standardWidth = window.Width;
        window.Width = 270;
        SettleLayout(window);
        Check(HasOpaqueBackground(nikasHeader) && narrowStatistics.IsVisible && !standardStatistics.IsVisible &&
            !string.IsNullOrEmpty(statisticsDescription) &&
            AutomationProperties.GetName(narrowStatistics) == statisticsDescription &&
            Descendants<TextBlock>(nikasHeader).Any(text => text.IsVisible && text.Text == "Сегодня, 13.01"),
            "A narrow NikaS day fits its short date and accessible counts in one opaque header");
        var allDayLabel = Descendants<TextBlock>(nikasDay).Single(block =>
            AutomationProperties.GetAutomationId(block) == "AgendaAllDayLabel");
        var labelText = new FormattedText(allDayLabel.Text, CultureInfo.GetCultureInfo("ru-RU"),
            allDayLabel.FlowDirection, new Typeface(allDayLabel.FontFamily, allDayLabel.FontStyle,
                allDayLabel.FontWeight, allDayLabel.FontStretch), allDayLabel.FontSize, allDayLabel.Foreground,
            VisualTreeHelper.GetDpi(allDayLabel).PixelsPerDip);
        Check(allDayLabel.IsVisible && allDayLabel.Text == "Весь день" &&
            allDayLabel.TextWrapping == TextWrapping.NoWrap && allDayLabel.ActualWidth + 1 >= labelText.Width,
            "The all-day label fits on one line in a tall, narrow panel");
        window.Width = standardWidth;
        SettleLayout(window);
        Check(standardStatistics.IsVisible && !narrowStatistics.IsVisible,
            "A wider NikaS day restores the full statistics row");

        var nikasScroll = Descendants<ScrollViewer>(nikasDay).Single(view =>
            AutomationProperties.GetName(view).EndsWith("рабочее время", StringComparison.Ordinal));
        var nikasSurface = (Grid)nikasScroll.Content;
        var ruler = nikasSurface.Children.OfType<FrameworkElement>().Single(element => element.GetType().Name == "TimeRuler");
        var marker = nikasSurface.Children.OfType<FrameworkElement>().Single(element =>
            element.GetType().Name == "CurrentTimeLine");
        Check(VisualTreeHelper.GetDrawing(ruler)?.Children.OfType<GeometryDrawing>().Any(item =>
                item.Brush is SolidColorBrush brush && brush.Color == Color.FromRgb(255, 241, 214) &&
                Math.Abs(item.Geometry.Bounds.Top - 240 * 1.1) < 0.1 &&
                Math.Abs(item.Geometry.Bounds.Height - 60 * 1.1) < 0.1) == true &&
            marker.IsVisible && VisualTreeHelper.GetDrawing(marker)?.Children.OfType<GeometryDrawing>().Any(item =>
                item.Brush is SolidColorBrush brush && brush.Color == Color.FromRgb(185, 28, 28)) == true,
            "The NikaS work-hours ruler keeps cream lunch bounds and a red current-time marker");

        var pastSurface = (Border)FindCard(nikasDay, "Past meeting").Content;
        var pastFill = ((SolidColorBrush)pastSurface.Background).Color;
        var activeCard = FindCard(nikasDay, "Active meeting");
        CheckTimelineGridlineEnds(nikasScroll, activeCard, useNikaS: true);
        var meetingLines = Descendants<TextBlock>(activeCard).ToArray();
        var activeLink = meetingLines.Last().Inlines.OfType<Hyperlink>().Single();
        var linkText = activeLink.Inlines.OfType<Run>().Single();
        Check(pastFill.R == pastFill.G && pastFill.R == pastFill.B &&
            ((Border)activeCard.Content).CornerRadius.TopLeft > 3 &&
            activeLink.Background is SolidColorBrush amber && amber.Color == Color.FromRgb(245, 196, 67) &&
            linkText.Text == "Открыть ВКС", "NikaS keeps past cards gray and the active meeting link in an amber final row");
        activeLink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, activeLink));
        Check(openedLink?.AbsoluteUri == meetingUrl, "The NikaS inline conference action sends the original URL");
        var upcomingLink = Descendants<TextBlock>(FindCard(nikasDay, "Upcoming meeting")).Last()
            .Inlines.OfType<Hyperlink>().Single();
        Check(upcomingLink.Inlines.OfType<Run>().Single().Text == "Открыть ВКС" &&
            upcomingLink.ReadLocalValue(TextElement.BackgroundProperty) == DependencyProperty.UnsetValue,
            "An upcoming 30-minute meeting shows the same conference command without the active highlight");
        upcomingLink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, upcomingLink));
        Check(openedLink?.AbsoluteUri == nextMeetingUrl, "A prefixed address opens the original conference URL");
        updateTime.Invoke(nikas, [date.AddHours(12)]);
        Check(linkText.Text == "Открыть ВКС" && activeLink.ReadLocalValue(TextElement.BackgroundProperty) == DependencyProperty.UnsetValue,
            "An ended meeting keeps the conference command and returns to a neutral appearance");

        conferenceOwner = "Example partner";
        timelineType.GetMethod("RefreshConferenceLabels")!.Invoke(nikas, null);
        Check(linkText.Text == "Открыть ВКС с Example partner" &&
            AutomationProperties.GetName(activeLink) == "Открыть ВКС с Example partner",
            "The visible meeting action updates in place with an accessible owner label");
        activeLink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, activeLink));
        Check(openedLink?.AbsoluteUri == meetingUrl, "Changing the caption never changes the original URL");
        conferenceOwner = null;
        timelineType.GetMethod("RefreshConferenceLabels")!.Invoke(nikas, null);
        Check(linkText.Text == "Открыть ВКС", "Clearing the owner restores the generic label");

        var fullDay = Activator.CreateInstance(timelineType, date, date, actions, workHours, lunchBreak,
            nikasAppearance, true)!;
        var fullDayElement = (FrameworkElement)timelineType.GetProperty("Element")!.GetValue(fullDay)!;
        populate.Invoke(fullDay, [nikasAppointments, ""]);
        window.Content = fullDayElement;
        SettleLayout(window);
        var fullDayScroll = Descendants<ScrollViewer>(fullDayElement).Single(view =>
            AutomationProperties.GetName(view).EndsWith("шкала времени", StringComparison.Ordinal));
        var fullDayRuler = GetTimeRuler(fullDayScroll);
        Check(HasTimeBand(fullDayRuler, Color.FromRgb(216, 225, 235), 0, 9, 0) &&
            HasTimeBand(fullDayRuler, Color.FromArgb(191, 225, 232, 240), 0, 9, 48) &&
            HasTimeBand(fullDayRuler, Color.FromRgb(216, 225, 235), 18, 24, 0) &&
            HasTimeBand(fullDayRuler, Color.FromArgb(191, 225, 232, 240), 18, 24, 48) &&
            HasTimeBand(fullDayRuler, Color.FromRgb(255, 241, 214), 13, 14, 48) &&
            FindCard(fullDayElement, "Evening meeting").IsVisible &&
            !HasTimeBand(ruler, Color.FromRgb(216, 225, 235), 0, 9, 0),
            "The full-day scale renders off-hours on the ruler and schedule while retaining lunch and evening meetings");

        var darkTimeline = Activator.CreateInstance(timelineType, date, date, actions, workHours, lunchBreak,
            nikasAppearance, false, true)!;
        populate.Invoke(darkTimeline, [nikasAppointments, ""]);
        statisticsAvailability.Invoke(darkTimeline, [true, true]);
        var darkList = Activator.CreateInstance(listType, date, date, actions, nikasAppearance, true)!;
        CheckDarkDayHeader(darkTimeline, "timeline");
        CheckDarkDayHeader(darkList, "list");
        CheckTimelineRowAlignment();

        void CheckDarkDayHeader(object view, string viewName)
        {
            var viewType = view.GetType();
            window.Content = viewType.GetProperty("Element")!.GetValue(view);
            SettleLayout(window);
            var header = (Border)viewType.GetProperty("DayHeader")!.GetValue(view)!;
            var heading = Descendants<TextBlock>(header).Single(text =>
                text.IsVisible && text.Text == "Вторник, 13 января");
            Check(HasOpaqueBackground(header) && ((SolidColorBrush)header.Background).Color == Color.FromRgb(32, 38, 46) &&
                heading.Foreground is SolidColorBrush foreground && foreground.Opacity == 1 &&
                foreground.Color == Color.FromRgb(243, 244, 246),
                $"The dark {viewName} shows light date text on an opaque dark header");
        }

        void CheckTimelineRowAlignment()
        {
            var row = new Grid { UseLayoutRounding = true };
            Grid.SetIsSharedSizeScope(row, true);
            var alignHeader = timelineType.GetMethod("AlignHeaderInRow", BindingFlags.Instance | BindingFlags.NonPublic)!;
            CalendarAppointment[][] meetingsByDay =
            [
                [new("timed", "calendar", "Обсуждение проекта", "", date.AddHours(10), date.AddHours(11), false, false)],
                [],
                [new("all-day", "calendar", "Согласование спецификации", "", date.AddDays(2), date.AddDays(3), true, false)]
            ];
            var views = new List<object>();
            var elements = new List<FrameworkElement>();
            for (int index = 0; index < meetingsByDay.Length; index++)
            {
                if (index > 0)
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                row.ColumnDefinitions.Add(new ColumnDefinition());

                var view = Activator.CreateInstance(timelineType, date.AddDays(index), date, actions,
                    workHours, lunchBreak, nikasAppearance, false)!;
                alignHeader.Invoke(view, [0]);
                populate.Invoke(view, [meetingsByDay[index], "Встреч нет"]);
                statisticsAvailability.Invoke(view, [true, true]);
                updateTime.Invoke(view, [date.AddHours(10).AddMinutes(20)]);
                var element = (FrameworkElement)timelineType.GetProperty("Element")!.GetValue(view)!;
                Grid.SetColumn(element, index * 2);
                row.Children.Add(element);
                views.Add(view);
                elements.Add(element);
            }

            window.Width = 972;
            window.Height = 460;
            var fixturePanel = CreateAgendaFixturePanel(row);
            window.Content = fixturePanel;
            SettleLayout(window);

            Check(Descendants<TextBlock>(elements[1]).Any(text => text.IsVisible && text.Text == "Встреч нет") &&
                FindCard(elements[2], meetingsByDay[2][0].Subject).IsVisible,
                "The adjacent columns show an empty notice and an all-day meeting");
            var scrolls = elements.Select(element => Descendants<ScrollViewer>(element).Single(scroll =>
                AutomationProperties.GetName(scroll).EndsWith("рабочее время", StringComparison.Ordinal))).ToArray();
            const double offset = 32;
            foreach (var scroll in scrolls)
                scroll.ScrollToVerticalOffset(offset);
            SettleLayout(window);
            Check(scrolls.All(scroll => Math.Abs(scroll.VerticalOffset - offset) <= 0.5),
                "The three adjacent hour scales share the same nonzero scroll offset in the test");

            var initialY = CheckAlignedTicks("Timed, empty, and all-day columns align the same hour tick");
            if (screenshotDirectory is { Length: > 0 })
            {
                Directory.CreateDirectory(screenshotDirectory);
                SaveWpfScreenshot(fixturePanel, Path.Combine(screenshotDirectory, "Agenda-Timeline-Row.png"));
            }
            foreach (var view in views)
                populate.Invoke(view, [Array.Empty<CalendarAppointment>(), ""]);
            SettleLayout(window);
            var clearedY = CheckAlignedTicks("The hour ticks stay aligned after the top sections are cleared");
            Check(clearedY < initialY - 0.5, "Clearing the top sections releases their shared height");

            double CheckAlignedTicks(string description)
            {
                // The 10:00 tick sits 66 DIP below the 09:00 start of working hours.
                var positions = scrolls.Select(scroll => GetTimeRuler(scroll).TranslatePoint(new Point(0, 66), row).Y)
                    .ToArray();
                Check(positions.Max() - positions.Min() <= 0.5,
                    $"{description} (Y: {string.Join(", ", positions.Select(y => $"{y:F1}"))})");
                return positions[0];
            }
        }

        static bool HasVisibleInlineNotice(DependencyObject root) => Descendants<TextBlock>(root).Any(block =>
            block.IsVisible && block.Text == outsideHoursNotice);

        static bool HasOpaqueBackground(FrameworkElement header) =>
            header is Border { Background: SolidColorBrush { Color.A: 255, Opacity: 1 } };
    }

    private static void SettleLayout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static FrameworkElement GetTimeRuler(ScrollViewer scroll) => ((Grid)scroll.Content).Children
        .OfType<FrameworkElement>().Single(element => element.GetType().Name == "TimeRuler");

    private static bool HasTimeBand(FrameworkElement ruler, Color color, int startHour, int endHour, double left) =>
        VisualTreeHelper.GetDrawing(ruler)?.Children.OfType<GeometryDrawing>().Any(item =>
            item.Brush is SolidColorBrush brush && brush.Color == color && item.Geometry.Bounds.Left == left &&
            Math.Abs(item.Geometry.Bounds.Top - startHour * 66) < 0.1 &&
            Math.Abs(item.Geometry.Bounds.Bottom - endHour * 66) < 0.1) == true;

    private static void CheckTimelineGridlineEnds(ScrollViewer timelineScroll, Button card, bool useNikaS = false)
    {
        var ruler = GetTimeRuler(timelineScroll);
        Rect[] ticks = VisualTreeHelper.GetDrawing(ruler)?.Children.OfType<GeometryDrawing>()
            .Select(drawing => drawing.Geometry.Bounds).Where(bounds => bounds.Height == 1 && bounds.Width > 48)
            .ToArray() ?? [];
        double cardRight = card.TranslatePoint(new Point(card.ActualWidth, 0), ruler).X;
        double radius = ((Border)card.Content).CornerRadius.TopRight;
        Check(ticks.Any(tick => tick.Left == (useNikaS ? 36 : 0)) && ticks.Any(tick => tick.Left == 40) &&
            ticks.All(tick => Math.Abs(cardRight - tick.Right - radius) <= 2),
            $"Hour and half-hour grid lines stop by the rounded meeting card corners ({(useNikaS ? "NikaS" : "classic")})");

        var lunchBands = VisualTreeHelper.GetDrawing(ruler)?.Children.OfType<GeometryDrawing>()
            .Select(drawing => drawing.Geometry.Bounds).Where(bounds =>
                Math.Abs(bounds.Top - 240 * 1.1) < 0.1 && Math.Abs(bounds.Height - 60 * 1.1) < 0.1)
            .ToArray() ?? [];
        Check(lunchBands.Any(band => band.Left == 0 && band.Right == 48) &&
            lunchBands.Any(band => band.Left == 48 && cardRight - band.Right is >= 1 and <= 5),
            "The 13:00–14:00 lunch band covers the time ruler and schedule up to the grid edge");
    }

    private static Button FindCard(DependencyObject root, string subject) => Descendants<Button>(root).Single(card =>
        AutomationProperties.GetName(card).EndsWith(", " + subject, StringComparison.Ordinal));

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
                yield return typed;
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    private static void Check(bool success, string name)
    {
        if (!success)
            throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
