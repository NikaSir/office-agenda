using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using OutlookAgenda;

internal static partial class Program
{
    private static void CheckMeetingReminderWindow()
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = AgendaType("MeetingReminderWindow");
        Uri? opened = null;
        Action<Uri> openLink = address => opened = address;
        var window = (Window)Activator.CreateInstance(type, members, binder: null, [openLink], culture: null)!;
        string? ownerLabel = null;
        type.GetProperty("ConferenceLabel", members)!.SetValue(window,
            (Func<Uri, string>)(_ => ownerLabel is null ? "Открыть ВКС" : $"Открыть ВКС с {ownerLabel}"));
        var add = type.GetMethod("AddReminder", members)!;
        var show = type.GetMethod("ShowPassively", members)!;
        var place = type.GetMethod("SetPlacement", members)!;
        var cornerType = AgendaType("AgendaReminderCorner");
        var start = new DateTime(2026, 12, 10, 15, 30, 0, DateTimeKind.Local);
        const string address = "https://vcs.example.org:9443/join?name=%D0%90#room";
        var meeting = new CalendarAppointment("entry", "store", "Совещание по плану", address,
            start, start.AddMinutes(45), false, false) { Attendees = ["Иван Петров", "Анна Смирнова"] };

        try
        {
            var card = Add(meeting, start.ToUniversalTime().AddHours(-24));
            var update = card.GetType().GetMethod("UpdateAppointment", members)!;
            var countdown = card.GetType().GetMethod("UpdateCountdown", members)!;
            show.Invoke(window, null);
            SettleLayout(window);

            var handle = new WindowInteropHelper(window).Handle;
            var work = Forms.Screen.PrimaryScreen!.WorkingArea;
            var expectedMargin = (int)Math.Round(16 * GetDpiForWindow(handle) / 96d);
            Check(GetWindowRect(handle, out var reminderBounds) && reminderBounds.Left >= work.Left &&
                reminderBounds.Top >= work.Top && Math.Abs(work.Right - reminderBounds.Right - expectedMargin) <= 1 &&
                Math.Abs(work.Bottom - reminderBounds.Bottom - expectedMargin) <= 1,
                "The reminder is inside the lower-right corner of the primary work area at the current DPI");

            foreach (var (corner, atLeft, atTop) in new[]
            {
                ("TopLeft", true, true), ("TopRight", false, true),
                ("BottomLeft", true, false), ("BottomRight", false, false)
            })
            {
                place.Invoke(window, ["unplugged display", Enum.Parse(cornerType, corner)]);
                var found = GetWindowRect(handle, out var bounds);
                var horizontal = atLeft ? bounds.Left - work.Left : work.Right - bounds.Right;
                var vertical = atTop ? bounds.Top - work.Top : work.Bottom - bounds.Bottom;
                Check(found && Math.Abs(horizontal - expectedMargin) <= 1 && Math.Abs(vertical - expectedMargin) <= 1,
                    $"Reminder honors {corner} and falls back to the primary work area for an unplugged monitor");
            }

            var buttons = ReminderFields(card).OfType<Button>().ToArray();
            var labels = ReminderFields(card).OfType<TextBlock>().ToArray();
            var dismiss = buttons.Single(button => Equals(button.Content, "Закрыть"));
            var join = buttons.Single(button => Equals(button.Content, "Открыть ВКС"));
            ownerLabel = "Example partner";
            card.GetType().GetMethod("RefreshConferenceLabel", members)!.Invoke(card, null);
            Check(Equals(join.Content, "Открыть ВКС с Example partner"), "An existing reminder displays the owner");
            ownerLabel = null;
            card.GetType().GetMethod("RefreshConferenceLabel", members)!.Invoke(card, null);
            Check(buttons.Length == 2 && !window.ShowActivated && !window.ShowInTaskbar && window.Topmost,
                "A passive meeting reminder keeps just the two requested commands");
            Check(new[] { "10.12 15:30–16:15", "До начала: 24:00:00", "Совещание по плану", $"Место: {address}",
                    "Участники: Иван Петров, Анна Смирнова" }
                .All(value => labels.Any(label => label.Text == value && label.Visibility == Visibility.Visible)),
                "Reminder shows the local appointment time, subject, place, and participants");
            countdown.Invoke(card, [start.ToUniversalTime().AddMinutes(-1)]);
            Check(labels.Any(label => label.Text == "До начала: 1:00") &&
                labels.Any(label => label.Text == "15:30–16:15") && window.IsVisible,
                "The final countdown updates the existing reminder");
            countdown.Invoke(card, [start.ToUniversalTime().AddMinutes(46)]);
            Check(labels.Any(label => label.Text == "Встреча завершилась") && window.IsVisible,
                "A shown reminder remains open after the meeting finishes");

            Check(join.IsEnabled && join.Focusable && dismiss.Focusable,
                "The reminder commands are reachable by keyboard");
            ClickReminderButton(join);
            Check(opened?.OriginalString == address && window.IsVisible,
                "Conference join forwards the full original URL and leaves the reminder open");

            var attendeeNames = Enumerable.Range(1, 50).Select(index => $"Участник {index}").ToArray();
            update.Invoke(card, [meeting with { Attendees = attendeeNames }, true, false]);
            SettleLayout(window);
            Check(labels.Any(label => label.Text.EndsWith("Участник 50", StringComparison.Ordinal)) &&
                ReminderFields(card).OfType<ScrollViewer>().Any(scroll => scroll.ExtentHeight > scroll.ViewportHeight) &&
                join.IsVisible && dismiss.IsVisible,
                "Long attendee lists scroll while both footer commands stay available");

            update.Invoke(card, [meeting with { IsPrivate = true }, true, true]);
            Check(!join.IsEnabled && join.Visibility == Visibility.Visible && labels.Any(label => label.Text == "Частная встреча") &&
                !labels.Any(label => label.Visibility == Visibility.Visible &&
                    (label.Text == "Совещание по плану" || label.Text.StartsWith("Место:", StringComparison.Ordinal) ||
                        label.Text.StartsWith("Участники:", StringComparison.Ordinal))),
                "A private reminder clears sensitive details and retains a disabled conference command");

            var secondStart = start.AddMinutes(4);
            const string secondAddress = "https://vcs.example.org/other-room";
            var secondMeeting = new CalendarAppointment("entry-2", "store", "Встреча с проектной группой", secondAddress,
                secondStart, secondStart.AddMinutes(25), false, false);
            update.Invoke(card, [meeting, false, false]);
            var stackedAt = start.ToUniversalTime().AddMinutes(-7);
            countdown.Invoke(card, [stackedAt]);
            var secondCard = Add(secondMeeting, stackedAt);
            SettleLayout(window);
            Check(ReminderCards(window).SequenceEqual([card, secondCard]) && AreStacked(card, secondCard, window),
                "Two meetings have separate cards with the newest nearest the bottom edge");
            Check(ReminderFields(secondCard).OfType<Button>().Count() == 2,
                "The second reminder provides its own two meeting commands");
            var secondJoin = ReminderButton(secondCard, "Открыть ВКС");
            ClickReminderButton(secondJoin);
            Check(opened?.OriginalString == secondAddress && window.IsVisible && ReminderCards(window).Length == 2,
                "Joining the second meeting uses its own link and keeps both cards open");

            var screenshotDirectory = Environment.GetEnvironmentVariable("AGENDA_UI_SCREENSHOTS");
            if (screenshotDirectory is { Length: > 0 })
            {
                Directory.CreateDirectory(screenshotDirectory);
                SaveWpfScreenshot((FrameworkElement)window.Content, Path.Combine(screenshotDirectory,
                    "Agenda-Meeting-Reminder-Stack.png"));
            }

            place.Invoke(window, [null, Enum.Parse(cornerType, "TopLeft")]);
            SettleLayout(window);
            Check(AreStacked(secondCard, card, window),
                "A top corner keeps the newest card nearest the top edge");
            place.Invoke(window, [null, Enum.Parse(cornerType, "BottomRight")]);
            SettleLayout(window);
            ClickReminderButton(dismiss);
            SettleLayout(window);
            Check(window.IsVisible && ReminderCards(window).SequenceEqual([secondCard]) && secondJoin.IsVisible,
                "Dismissing an older card leaves the other meeting and its commands visible");

            int cardCount = Math.Max(12, (int)Math.Ceiling(work.Height * 96d / GetDpiForWindow(handle) / 100));
            var newest = secondCard;
            for (int index = 0; index < cardCount; index++)
            {
                var time = secondStart.AddMinutes(index + 1);
                newest = Add(new CalendarAppointment($"extra-{index}", "store", $"Следующая встреча {index + 1}",
                    "", time, time.AddMinutes(15), false, false), stackedAt);
            }
            SettleLayout(window);
            var stackScroll = ReminderFields(window).OfType<ScrollViewer>().Single(scroll =>
                ReminderFields(scroll).Contains(secondCard));
            Check(stackScroll.ScrollableHeight > 0 && GetWindowRect(handle, out var stackBounds) &&
                stackBounds.Left >= work.Left && stackBounds.Right <= work.Right &&
                stackBounds.Top >= work.Top && stackBounds.Bottom <= work.Bottom &&
                Math.Abs(work.Bottom - stackBounds.Bottom - expectedMargin) <= 1,
                "An overflowing reminder stack scrolls within the monitor working area");
            Check(CardFitsInWindow(newest, window),
                "The newest card is reachable immediately when the stack overflows");
            stackScroll.ScrollToTop();
            SettleLayout(window);
            Check(stackScroll.VerticalOffset == 0 && CardFitsInWindow(secondCard, window),
                "Scrolling back keeps the oldest card accessible");
            foreach (var extra in ReminderCards(window).Where(item => !ReferenceEquals(item, secondCard)))
                ClickReminderButton(ReminderButton(extra, "Закрыть"));
            ClickReminderButton(ReminderButton(secondCard, "Закрыть"));
            Check(!window.IsVisible, "Dismissing the last reminder closes the stack");
        }
        finally
        {
            if (window.IsVisible)
                window.Close();
        }

        Border Add(CalendarAppointment appointment, DateTime nowUtc) =>
            (Border)add.Invoke(window, [appointment, nowUtc, false, false])!;
    }

    private static void CheckReminderStackSchedule()
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var main = new MainWindow();
        var type = typeof(MainWindow);
        var reminder = type.GetField("_reminderWindow", members)!;
        var tick = type.GetMethod("UpdateMeetingReminders", members)!;
        var preferences = type.GetField("_preferences", members)!.GetValue(main)!;
        var preference = preferences.GetType().GetProperty("Reminders")!;
        var previous = preference.GetValue(preferences);
        try
        {
            ((EdgeDockController)type.GetField("_dock", members)!.GetValue(main)!).Dispose();
            preference.SetValue(preferences, AgendaType("AgendaReminderPreferences")
                .GetProperty("Default", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
            var start = new DateTime(2026, 12, 10, 14, 0, 0, DateTimeKind.Local);
            var first = new CalendarAppointment("first", "fixture", "Первая встреча", "",
                start, start.AddMinutes(1), false, false);
            var second = new CalendarAppointment("second", "fixture", "Вторая встреча", "",
                start.AddMinutes(4), start.AddMinutes(34), false, false);
            var range = Activator.CreateInstance(AgendaType("CalendarRange"), start.Date, 2)!;
            var snapshotType = AgendaType("CalendarSnapshot");
            var merge = snapshotType.GetMethod("Merge")!;
            object? lastSnapshot = null;
            var appointmentRead = new CalendarReadResult([first, second], 0);

            var shell = Tick(start.AddMinutes(-15))!;
            var firstCard = ReminderCards(shell).Single();
            Check(ReminderLabel(firstCard, first.Subject), "The first upcoming meeting opens its own reminder");

            Check(ReferenceEquals(shell, Tick(start.AddMinutes(-11))) && ReminderCards(shell).Length == 2 &&
                ReminderCards(shell).Any(card => ReminderLabel(card, second.Subject)),
                "A later meeting opens its own card while the earlier reminder remains open");
            var secondCard = ReminderCards(shell).Single(card => !ReferenceEquals(card, firstCard));
            ClickReminderButton(ReminderButton(secondCard, "Закрыть"));
            Tick(start.AddMinutes(-10));
            Check(ReminderCards(shell).SequenceEqual([firstCard]),
                "A dismissed card does not reopen within the same phase");

            Tick(start.AddMinutes(-1));
            secondCard = ReminderCards(shell).Single(card => !ReferenceEquals(card, firstCard));
            Check(ReminderLabel(firstCard, "До начала: 1:00") && ReminderLabel(secondCard, "До начала: 5:00"),
                "A single tick advances existing cards and reopens a different meeting at its next phase");
            ClickReminderButton(ReminderButton(secondCard, "Закрыть"));
            Tick(start.AddMinutes(3));
            secondCard = ReminderCards(shell).Single(card => !ReferenceEquals(card, firstCard));
            Check(ReminderLabel(firstCard, "Встреча завершилась") && ReminderLabel(secondCard, "До начала: 1:00"),
                "A completed meeting left open does not suppress the next meeting's one-minute reminder");
            ClickReminderButton(ReminderButton(firstCard, "Закрыть"));
            Check(ReminderCards(shell).SequenceEqual([secondCard]),
                "Closing the previous meeting leaves the final reminder for the next meeting open");
            ClickReminderButton(ReminderButton(secondCard, "Закрыть"));
            Tick(start.AddMinutes(3).AddSeconds(1));
            Check(reminder.GetValue(main) is null && !shell.IsVisible,
                "Closing the last card clears the shell without reopening the same final phase");

            var later = start.AddHours(1);
            var completed = new CalendarAppointment("completed", "fixture", "Завершённое совещание", "",
                later, later.AddMinutes(1), false, false);
            var canceled = new CalendarAppointment("canceled", "fixture", "Отменённая встреча",
                "https://vcs.example.org/canceled", later, later.AddMinutes(30), false, false);
            var deleted = new CalendarAppointment("deleted", "fixture", "Удалённая встреча",
                "https://vcs.example.org/deleted", later, later.AddMinutes(30), false, false);
            var before = later.AddMinutes(-10);
            shell = ApplySnapshot(before, new CalendarReadResult([completed, canceled, deleted], 0))!;
            var originalCards = ReminderCards(shell);
            Check(originalCards.Length == 3, "The refresh scenarios begin with three independent reminders");
            ApplySnapshot(before.AddSeconds(1), null);
            Check(ReminderCards(shell).SequenceEqual(originalCards),
                "An unavailable Outlook snapshot leaves all reminders in place");
            ApplySnapshot(before.AddSeconds(2), new CalendarReadResult([], 0), before.AddMinutes(-10));
            Check(ReminderCards(shell).SequenceEqual(originalCards),
                "An expired complete Outlook snapshot cannot remove a reminder");
            ApplySnapshot(before.AddSeconds(3), new CalendarReadResult([completed], 1));
            Check(ReminderCards(shell).SequenceEqual(originalCards),
                "Absence from a partial Outlook result leaves those reminders in place");

            var canceledUpdate = canceled with { };
            typeof(CalendarAppointment).GetProperty("IsCanceled", members)!.SetValue(canceledUpdate, true);
            ApplySnapshot(before.AddSeconds(4), new CalendarReadResult([completed, canceledUpdate], 1));
            Check(ReminderCards(shell).Length == 2 &&
                ReminderCards(shell).Any(card => ReminderLabel(card, deleted.Subject)) &&
                !ReminderCards(shell).Any(card => ReminderLabel(card, canceled.Subject)),
                "An explicit cancellation in a partial result removes only its own reminder");

            ApplySnapshot(later.AddMinutes(-5), new CalendarReadResult([completed, canceledUpdate], 0));
            var completedCard = ReminderCards(shell).Single();
            Check(ReminderLabel(completedCard, completed.Subject),
                "A complete result removes the deleted reminder without replaying the canceled meeting at its next threshold");
            ApplySnapshot(later.AddMinutes(2), new CalendarReadResult([completed], 0));
            Check(ReminderCards(shell).SequenceEqual([completedCard]) &&
                ReminderLabel(completedCard, "Встреча завершилась"),
                "A completed meeting that remains in Outlook keeps its original reminder");
            ClickReminderButton(ReminderButton(completedCard, "Закрыть"));

            var originalStart = later.AddHours(1);
            const string updatedAddress = "https://updated.example.org/join";
            var moved = new CalendarAppointment("moved", "fixture", "Исходная встреча",
                "https://vcs.example.org/old", originalStart, originalStart.AddMinutes(30), false, false);
            shell = ApplySnapshot(originalStart.AddMinutes(-10), new CalendarReadResult([moved], 0))!;
            var movedCard = ReminderCards(shell).Single();
            var earlier = Move(moved, originalStart.AddMinutes(-5));
            ApplySnapshot(originalStart.AddMinutes(-9), new CalendarReadResult([earlier], 0));
            Check(ReminderCards(shell).SequenceEqual([movedCard]) && ReminderLabel(movedCard, "До начала: 4:00") &&
                Equals(ReminderButton(movedCard, "Открыть ВКС").ToolTip, "updated.example.org") &&
                ReminderLabel(movedCard, $"Место: {updatedAddress}"),
                "A move within the reminder lead updates that card's time and conference link");

            var tomorrow = Move(earlier, originalStart.AddDays(1));
            var tomorrowRead = new CalendarReadResult([tomorrow], 0);
            Check(ApplySnapshot(originalStart.AddMinutes(-8), tomorrowRead) is null && !shell.IsVisible,
                "A move to the next day outside the reminder lead closes the stale stack");
            Check(ApplySnapshot(tomorrow.Start.AddMinutes(-16), tomorrowRead) is null,
                "The rescheduled reminder stays closed until its new first threshold");
            var newShell = ApplySnapshot(tomorrow.Start.AddMinutes(-15), tomorrowRead);
            Check(newShell is not null && ReminderCards(newShell) is [var newCard] &&
                ReminderLabel(newCard, "До начала: 15:00"),
                "A moved meeting starts a new reminder schedule at its new time");

            Window? Tick(DateTime time) => ApplySnapshot(time, appointmentRead);

            Window? ApplySnapshot(DateTime time, CalendarReadResult? read, DateTime? readAt = null)
            {
                object? snapshot = null;
                if (read is not null)
                {
                    snapshot = Activator.CreateInstance(snapshotType, range, read, (readAt ?? time).ToUniversalTime());
                    if (readAt is null)
                        snapshot = lastSnapshot = merge.Invoke(snapshot, [lastSnapshot, time.Date]);
                }
                tick.Invoke(main, [time, snapshot]);
                return (Window?)reminder.GetValue(main);
            }

            static CalendarAppointment Move(CalendarAppointment appointment, DateTime newStart)
            {
                var newEnd = newStart.AddMinutes(30);
                return appointment with
                {
                    Location = updatedAddress, Start = newStart, End = newEnd,
                    StartUtc = newStart.ToUniversalTime(), EndUtc = newEnd.ToUniversalTime()
                };
            }
        }
        finally
        {
            preference.SetValue(preferences, previous);
            main.Close();
        }
    }

    private static Border[] ReminderCards(Window window) =>
        ((IEnumerable<Border>)window.GetType().GetProperty("Cards", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(window)!).ToArray();

    private static Button ReminderButton(Border card, string content) =>
        ReminderFields(card).OfType<Button>().Single(button => Equals(button.Content, content));

    private static void ClickReminderButton(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static bool ReminderLabel(Border card, string text) => ReminderFields(card).OfType<TextBlock>()
        .Any(label => label.Visibility == Visibility.Visible && label.Text == text);

    private static bool AreStacked(Border upper, Border lower, Window window)
    {
        var upperPosition = upper.TranslatePoint(new Point(), window);
        var lowerPosition = lower.TranslatePoint(new Point(), window);
        return upper.ActualHeight > 0 && lower.ActualHeight > 0 &&
            Math.Abs(upperPosition.X - lowerPosition.X) <= 1 &&
            upperPosition.Y + upper.ActualHeight < lowerPosition.Y;
    }

    private static bool CardFitsInWindow(Border card, Window window)
    {
        double top = card.TranslatePoint(new Point(), window).Y;
        return card.ActualHeight > 0 && top >= -1 && top + card.ActualHeight <= window.ActualHeight + 1;
    }

    private static IEnumerable<DependencyObject> ReminderFields(DependencyObject parent)
    {
        foreach (var item in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return item;
            foreach (var descendant in ReminderFields(item))
                yield return descendant;
        }
    }
}
