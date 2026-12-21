using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OutlookAgenda;

internal static partial class Program
{
    private const double TimelineTolerance = 0.5;

    private static void CheckMainTimelineReflow()
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var type = typeof(MainWindow);
        var window = new MainWindow { Width = 900, Height = 460, Opacity = 0 };
        try
        {
            // Keep the real DaysGrid and its resize handlers while isolating the fixture from Outlook and monitor bounds.
            var onLoaded = type.GetMethod("OnLoaded", privateInstance)!.CreateDelegate<RoutedEventHandler>(window);
            window.Loaded -= onLoaded;
            var dock = (EdgeDockController)type.GetField("_dock", privateInstance)!.GetValue(window)!;
            dock.Dispose();
            window.ShowActivated = true;
            var preferences = type.GetField("_preferences", privateInstance)!.GetValue(window)!;
            var preferencesType = preferences.GetType();
            var rowsProperty = preferencesType.GetProperty("Rows")!;
            var scaleProperty = preferencesType.GetProperty("CalendarScale")!;
            var applyScale = type.GetMethod("ApplyCalendarScale", privateInstance)!;
            var layoutDays = type.GetMethod("LayoutDays", privateInstance)!;
            rowsProperty.SetValue(preferences, 1);
            SetEnum("ViewMode", "WorkHours");
            SetEnum("Appearance", "NikaS");
            SetEnum("ColorMode", "Light");
            preferencesType.GetProperty("WorkHours")!.SetValue(preferences,
                AgendaType("AgendaWorkHours").GetProperty("Default")!.GetValue(null));
            type.GetMethod("ApplyAppearance", privateInstance)!.Invoke(window, null);
            scaleProperty.SetValue(preferences, 100);
            applyScale.Invoke(window, null);

            var date = DateTime.Today;
            var range = Activator.CreateInstance(AgendaType("CalendarRange"), date, 9)!;
            var appointments = new List<CalendarAppointment>();
            foreach (int day in new[] { 0, 3, 4, 5, 8 })
            {
                var start = date.AddDays(day).AddHours(10);
                appointments.Add(new($"timed-{day}", "fixture", "Совещание", "", start, start.AddHours(1), false, false));
            }
            foreach (int day in new[] { 2, 6 })
            {
                var start = date.AddDays(day);
                for (int item = 0; item < 6; item++)
                    appointments.Add(new($"all-day-{day}-{item}", "fixture", $"Событие {item + 1}", "",
                        start, start.AddDays(1), true, false));
            }
            var snapshot = Activator.CreateInstance(AgendaType("CalendarSnapshot"), range,
                new CalendarReadResult(appointments, 0), DateTime.Now);
            type.GetField("_snapshot", privateInstance)!.SetValue(window, snapshot);

            var daysGrid = (Grid)window.FindName("DaysGrid");
            window.Show();
            SettleLayout(window);
            Check(GetDays(daysGrid, 3, 1).All(day => day.Time.ViewportHeight > 0),
                "The main calendar starts with three usable day columns");

            var firstRow = GetDays(daysGrid, 3, 1);
            Check(firstRow[2].AllDay.ScrollableHeight > 48, "The all-day list in the resize fixture can scroll");
            foreach (var day in firstRow)
                day.Time.ScrollToVerticalOffset(32);
            SettleLayout(window);
            Check(firstRow.All(day => CloseTo(day.Time.VerticalOffset, 32)),
                "All three day scales reach the same nonzero offset");
            CheckAlignedTimelineRows(daysGrid, firstRow, "equal scroll offsets", requireVisibleTick: true);

            double allDayOffset = firstRow[2].AllDay.VerticalOffset;
            firstRow[0].Time.ScrollToVerticalOffset(64);
            SettleLayout(window);
            Check(CloseTo(firstRow[0].Time.VerticalOffset, 64) &&
                firstRow.Skip(1).All(day => CloseTo(day.Time.VerticalOffset, 32)) &&
                CloseTo(firstRow[2].AllDay.VerticalOffset, allDayOffset),
                "Scrolling one scale leaves adjacent scales and the all-day list in place");

            firstRow[2].AllDay.ScrollToVerticalOffset(48);
            SettleLayout(window);
            Check(CloseTo(firstRow[0].Time.VerticalOffset, 64) &&
                firstRow.Skip(1).All(day => CloseTo(day.Time.VerticalOffset, 32)) &&
                CloseTo(firstRow[2].AllDay.VerticalOffset, 48),
                "Scrolling the all-day list leaves all timed scales in place");
            CheckAlignedTimelineRows(daysGrid, firstRow, "independent scroll offsets");

            var secondDay = firstRow[1].Element;
            SetRows(2);
            CheckAlignedTimelineRows(daysGrid, GetDays(daysGrid, 3, 2), "three columns by two rows");
            Resize(820, 460, 2, 2);
            Resize(550, 460, 1, 2);
            var singleColumn = GetDays(daysGrid, 1, 2);
            Check(ReferenceEquals(singleColumn[1].Element, secondDay) &&
                CloseTo(singleColumn[0].Time.VerticalOffset, 64) &&
                CloseTo(singleColumn[1].Time.VerticalOffset, 32),
                "A day moving to another row keeps its view and scroll position");
            Resize(610, 460, 2, 2);
            Resize(900, 460, 3, 2);
            Check(ReferenceEquals(GetDays(daysGrid, 3, 2)[1].Element, secondDay),
                "Expanding the main window moves the retained day back to the first row");

            SetRows(3);
            Resize(900, 280, 3, 3);
            var compactDays = GetDays(daysGrid, 3, 3);
            Check(compactDays.All(day => day.Time.ViewportHeight > 0),
                "All nine time scales remain usable at the minimum window height");
            compactDays[0].Time.ScrollToBottom();
            SettleLayout(window);
            var oldBottom = compactDays[0].Time.VerticalOffset;
            Resize(900, 600, 3, 3);
            var taller = GetDays(daysGrid, 3, 3);
            Check(taller[0].Time.ScrollableHeight < oldBottom &&
                CloseTo(taller[0].Time.VerticalOffset, taller[0].Time.ScrollableHeight),
                "Increasing the window height clamps a previous bottom offset to the new scrollable range");
            SetRows(2);
            CheckAlignedTimelineRows(daysGrid, GetDays(daysGrid, 3, 2), "after reducing to two rows");
            SetRows(1);
            CheckAlignedTimelineRows(daysGrid, GetDays(daysGrid, 3, 1), "after reducing to one row");

            SetEnum("ViewMode", "Timeline");
            layoutDays.Invoke(window, [false, false]);
            window.Width = 610;
            SettleLayout(window);
            var fullDay = GetDays(daysGrid, 2, 1, "шкала времени");
            foreach (var day in fullDay)
                day.Time.ScrollToVerticalOffset(625);
            window.Width = 900;
            SettleLayout(window);
            fullDay = GetDays(daysGrid, 3, 1, "шкала времени");
            Check(fullDay.Take(2).All(day => CloseTo(day.Time.VerticalOffset, 625)),
                "The full-day timeline retains the first two offsets when a third date appears");
            fullDay[2].Time.ScrollToVerticalOffset(625);
            SettleLayout(window);
            CheckAlignedTimelineRows(daysGrid, fullDay, "full-day timeline after width reflow",
                requireVisibleTick: true, tenOClock: 660);

            SetEnum("ViewMode", "WorkHours");
            layoutDays.Invoke(window, [false, false]);
            SettleLayout(window);
            CheckThemeRebuild();
            CheckCalendarScale();
            CheckTimelineDpi(window, daysGrid);

            void CheckCalendarScale()
            {
                ((Thumb)window.FindName("MoveGrip")).Focus();
                var original = GetDays(daysGrid, 3, 1);
                original[0].Time.ScrollToVerticalOffset(48);
                original[1].Time.ScrollToVerticalOffset(96);
                original[2].Time.ScrollToVerticalOffset(72);
                original[2].AllDay.ScrollToVerticalOffset(48);
                SettleLayout(window);
                var panelSize = new Size(window.ActualWidth, window.ActualHeight);
                var deviceScale = VisualTreeHelper.GetDpi(daysGrid).DpiScaleY;
                double originalHour = HourSpacing(original[0]);
                double originalCard = MeetingHeight(original[0]);
                double thirdTimed = original[2].Time.VerticalOffset;
                double thirdAllDay = original[2].AllDay.VerticalOffset;
                Check(CloseTo(thirdTimed, 72) && CloseTo(thirdAllDay, 48),
                    $"A temporarily hidden day has timed and all-day scroll positions ({thirdTimed:F2} and {thirdAllDay:F2} DIP)");

                SetCalendarScale(150);
                var enlarged = GetDays(daysGrid, 2, 1);
                Check(new Size(window.ActualWidth, window.ActualHeight) == panelSize &&
                    VisualTreeHelper.GetDpi(daysGrid).DpiScaleY == deviceScale &&
                    CloseTo(HourSpacing(enlarged[0]), originalHour * 1.5) &&
                    CloseTo(MeetingHeight(enlarged[0]), originalCard * 1.5),
                    "Calendar zoom scales the time ruler and meeting cards independently of the outer window and Windows DPI");
                Check(ReferenceEquals(enlarged[0].Element, original[0].Element) &&
                    CloseTo(enlarged[0].Time.VerticalOffset, 48) && CloseTo(enlarged[1].Time.VerticalOffset, 96),
                    "Zoom preserves visible days and their individual scroll positions");
                CheckAlignedTimelineRows(daysGrid, enlarged, "150% calendar zoom");

                SetCalendarScale(100);
                var restored = GetDays(daysGrid, 3, 1);
                Check(CloseTo(restored[2].Time.VerticalOffset, thirdTimed) &&
                    CloseTo(restored[2].AllDay.VerticalOffset, thirdAllDay),
                    $"A date hidden by zoom regains its timed and all-day scroll positions when it returns " +
                    $"(expected {thirdTimed:F2} and {thirdAllDay:F2} DIP; " +
                    $"actual {restored[2].Time.VerticalOffset:F2} and {restored[2].AllDay.VerticalOffset:F2} DIP)");

                SetEnum("ViewMode", "List");
                layoutDays.Invoke(window, [false, false]);
                SettleLayout(window);
                var thirdList = ThirdDayList();
                var selected = thirdList.Items.Cast<object>().Single(item => item.ToString() == "Событие 3");
                thirdList.SelectedItem = selected;
                SetCalendarScale(150);
                Check(daysGrid.Children.Count == 2, "Calendar zoom also reflows the meeting list");
                SetCalendarScale(100);
                Check(ThirdDayList().SelectedItem?.ToString() == selected.ToString(),
                    "A meeting list remembers its selection when its day is temporarily hidden by zoom");

                SetEnum("ViewMode", "WorkHours");
                layoutDays.Invoke(window, [false, false]);
                SettleLayout(window);

                void SetCalendarScale(int percent)
                {
                    scaleProperty.SetValue(preferences, percent);
                    applyScale.Invoke(window, null);
                    SettleLayout(window);
                }

                double HourSpacing(DayTimeline day) => VerticalSize(GetTimeRuler(day.Time), 66);
                double MeetingHeight(DayTimeline day)
                {
                    var card = FindCard(day.Element, "Совещание");
                    return VerticalSize(card, card.ActualHeight);
                }
                double VerticalSize(FrameworkElement element, double height) =>
                    element.TranslatePoint(new Point(0, height), window).Y - element.TranslatePoint(new Point(0, 0), window).Y;
                ListBox ThirdDayList() => Descendants<ListBox>(daysGrid.Children.OfType<FrameworkElement>()
                    .Single(day => Grid.GetColumn(day) == 4)).Single();
            }

            void CheckThemeRebuild()
            {
                var applyTheme = type.GetMethod("ApplyCalendarAppearance", privateInstance)!;
                window.Activate();
                SettleLayout(window);
                var before = FindCard(GetDays(daysGrid, 3, 1)[0].Element, "Совещание");
                Check(before.Focus() && ReferenceEquals(Keyboard.FocusedElement, before),
                    "A specific meeting has keyboard focus before changing the calendar theme");
                SetEnum("ColorMode", "Dark");
                applyTheme.Invoke(window, [false]);
                layoutDays.Invoke(window, [false, false]);
                SettleLayout(window);
                var after = FindCard(GetDays(daysGrid, 3, 1)[0].Element, "Совещание");
                Check(!ReferenceEquals(before, after) && ReferenceEquals(Keyboard.FocusedElement, after),
                    "The same meeting regains keyboard focus in the rebuilt timeline");

                var control = (Thumb)window.FindName("MoveGrip");
                Check(control.Focus(), "A control outside the timetable can hold keyboard focus");
                applyTheme.Invoke(window, [true]);
                layoutDays.Invoke(window, [false, false]);
                SettleLayout(window);
                Check(ReferenceEquals(Keyboard.FocusedElement, control),
                    "Changing contrast leaves keyboard focus on an unrelated control");
                var panel = (Border)window.FindName("PanelSurface");
                var warning = (Border)window.FindName("WarningSurface");
                Check(panel.Background is SolidColorBrush { Opacity: 1 } background &&
                    background.Color == SystemColors.WindowColor &&
                    SameColor(panel.BorderBrush, SystemColors.WindowTextBrush) &&
                    SameColor(warning.Background, SystemColors.HighlightBrush) &&
                    SameColor(((TextBlock)warning.Child).Foreground, SystemColors.HighlightTextBrush),
                    "The panel and warning use an opaque, paired Windows contrast palette");
                var contrastedDay = GetDays(daysGrid, 3, 1)[0];
                var contrastedCard = FindCard(contrastedDay.Element, "Совещание");
                Check(contrastedCard.Focus(), "A meeting on the contrast timeline can be focused");
                var cardSurface = (Border)contrastedCard.Content;
                var title = Descendants<TextBlock>(contrastedCard).Single(text => text.Text == "Совещание");
                Check(SameColor(cardSurface.Background, SystemColors.HighlightBrush) &&
                    SameColor(title.Foreground, SystemColors.HighlightTextBrush) &&
                    VisualTreeHelper.GetDrawing(GetTimeRuler(contrastedDay.Time))?.Children
                        .OfType<GeometryDrawing>().Any(item => SameColor(item.Brush, SystemColors.WindowTextBrush)) == true,
                    "Focused meeting text and ruler marks use their Windows contrast colors");

                CheckEdgeContrast(dock);
                SetEnum("ColorMode", "Light");
                applyTheme.Invoke(window, [false]);
                layoutDays.Invoke(window, [false, false]);
                SettleLayout(window);
            }

            void SetEnum(string name, string value)
            {
                if (preferencesType.GetProperty(name) is { } property)
                    property.SetValue(preferences, Enum.Parse(property.PropertyType, value));
            }

            void SetRows(int rows)
            {
                // This is the row preference consumed by LayoutDays after settings are saved.
                rowsProperty.SetValue(preferences, rows);
                layoutDays.Invoke(window, [false, false]);
                SettleLayout(window);
            }

            void Resize(double width, double height, int columns, int rows)
            {
                window.Width = width;
                window.Height = height;
                SettleLayout(window);
                var days = GetDays(daysGrid, columns, rows);
                CheckAlignedTimelineRows(daysGrid, days, $"window {width}×{height} DIP, {columns} columns × {rows} rows");
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void CheckEdgeContrast(EdgeDockController dock)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(EdgeDockController);
        var edge = (Window)type.GetMethod("CreateEdgeWindow", privateInstance)!.Invoke(dock, null)!;
        try
        {
            var button = (Button)edge.Content;
            var chevron = (TextBlock)button.Content;
            button.ApplyTemplate();
            var border = (Border)VisualTreeHelper.GetChild(button, 0);
            Check(SameColor(border.Background, SystemColors.WindowBrush) &&
                SameColor(border.BorderBrush, SystemColors.WindowTextBrush) &&
                SameColor(chevron.Foreground, SystemColors.WindowTextBrush),
                "The edge tab uses the Windows contrast palette in its actual template");
            type.GetMethod("ApplyAppearance", privateInstance)!.Invoke(dock, [true, false]);
            Check(border.Background is SolidColorBrush { Color: var dark } && dark == Color.FromRgb(32, 38, 46) &&
                chevron.Foreground is SolidColorBrush { Color: var light } && light == Color.FromRgb(243, 244, 246),
                "The existing edge tab follows the dark calendar palette");
        }
        finally
        {
            edge.Close();
        }
    }

    private static bool SameColor(Brush? first, Brush second) => first is SolidColorBrush actual &&
        second is SolidColorBrush expected && actual.Color == expected.Color;

    private static void CheckTimelineDpi(Window window, Grid daysGrid)
    {
        window.Height = 460;
        SettleLayout(window);
        foreach (var day in GetDays(daysGrid, 3, 1))
            day.Time.ScrollToTop();
        SettleLayout(window);

        // SetRootDpi requires a visual without a parent. The detached grid still uses the real day views and row groups.
        ((Grid)VisualTreeHelper.GetParent(daysGrid)).Children.Remove(daysGrid);
        daysGrid.UseLayoutRounding = true;
        var size = new Size(864, 432);
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0, 1.0 })
        {
            VisualTreeHelper.SetRootDpi(daysGrid, new DpiScale(scale, scale));
            // Recompute the detached layout and drawings at each scale, even when the bounds stay the same.
            foreach (var visual in Descendants<UIElement>(daysGrid))
            {
                visual.InvalidateMeasure();
                visual.InvalidateVisual();
            }
            daysGrid.InvalidateMeasure();
            daysGrid.Measure(size);
            daysGrid.Arrange(new Rect(size));
            daysGrid.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            daysGrid.UpdateLayout();
            var days = GetDays(daysGrid, 3, 1);
            Check(days.All(day => VisualTreeHelper.GetDpi(GetTimeRuler(day.Time)).DpiScaleY == scale &&
                CloseTo(day.Time.VerticalOffset, 0)),
                $"Detached WPF day scales use {scale:P0} DPI with zero scroll offset");
            CheckAlignedTimelineRows(daysGrid, days, $"WPF scale {scale:P0}", requireVisibleTick: true);
        }
    }

    private static DayTimeline[] GetDays(Grid grid, int columns, int rows, string scaleName = "рабочее время")
    {
        var elements = grid.Children.OfType<FrameworkElement>()
            .OrderBy(Grid.GetRow).ThenBy(Grid.GetColumn).ToArray();
        Check(elements.Length == columns * rows &&
            grid.ColumnDefinitions.Count == 2 * columns - 1 && grid.RowDefinitions.Count == 2 * rows - 1 &&
            elements.Select((day, index) => Grid.GetRow(day) == 2 * (index / columns) &&
                Grid.GetColumn(day) == 2 * (index % columns)).All(correct => correct),
            $"Days fill a {columns}×{rows} grid in row order ({grid.ActualWidth:F1} DIP content width)");
        var days = elements.Select(day => new DayTimeline(day, TimelineScroller(day, scaleName),
            TimelineScroller(day, "события на весь день"))).ToArray();
        var today = DateTime.Today;
        var russian = CultureInfo.GetCultureInfo("ru-RU");
        Check(days.Select((day, index) => AutomationProperties.GetName(day.Time).EndsWith(
            $", {today.AddDays(index).ToString("d MMMM", russian)}, {scaleName}", StringComparison.Ordinal))
            .All(inOrder => inOrder), "Calendar dates are consecutive in visual row order");
        return days;
    }

    private static ScrollViewer TimelineScroller(FrameworkElement day, string name) =>
        Descendants<ScrollViewer>(day).Single(scroll =>
            AutomationProperties.GetName(scroll).EndsWith(name, StringComparison.Ordinal));

    private static void CheckAlignedTimelineRows(Grid grid, DayTimeline[] days, string scenario,
        bool requireVisibleTick = false, double tenOClock = 66)
    {
        foreach (var row in days.GroupBy(day => Grid.GetRow(day.Element)))
        {
            var positions = row.Select(day =>
            {
                var ruler = GetTimeRuler(day.Time);
                var ticks = VisualTreeHelper.GetDrawing(ruler)?.Children.OfType<GeometryDrawing>()
                    .Select(item => item.Geometry.Bounds)
                    .Where(bounds => bounds.Height == 1 && bounds.Width > 48)
                    .Select(bounds => bounds.Top).ToArray() ?? [];
                Check(ticks.Any(tick => CloseTo(tick, tenOClock)) && ticks.Any(tick => CloseTo(tick, tenOClock + 66)),
                    $"The time ruler renders the 10:00 and 11:00 ticks ({scenario})");
                double hourY = ruler.TranslatePoint(new Point(0, tenOClock), grid).Y;
                double viewportY = ruler.TranslatePoint(new Point(0, tenOClock), day.Time).Y;
                if (requireVisibleTick)
                    Check(viewportY >= 0 && viewportY < day.Time.ViewportHeight, $"10:00 is visible ({scenario})");
                return hourY + day.Time.VerticalOffset;
            }).ToArray();
            var scale = VisualTreeHelper.GetDpi(grid).DpiScaleY;
            double pixelSpread = Math.Round(positions.Max() * scale) - Math.Round(positions.Min() * scale);
            Check(positions.Max() - positions.Min() <= TimelineTolerance && pixelSpread <= 1,
                $"Aligned 10:00 grid lines in row {row.Key / 2 + 1} ({scenario}; adjusted Y: " +
                $"{string.Join(", ", positions.Select(position => $"{position:F2}"))} DIP)");
        }
    }

    private static bool CloseTo(double measured, double expected) => Math.Abs(measured - expected) <= TimelineTolerance;

    private sealed record DayTimeline(FrameworkElement Element, ScrollViewer Time, ScrollViewer AllDay);
}
