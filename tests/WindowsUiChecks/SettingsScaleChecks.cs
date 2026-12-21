using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

internal static partial class Program
{
    private static void CheckSettingsScaleAndResize(Forms.Form settings, Forms.TabPage calendarTab)
    {
        var scale = DescendantControls(settings).OfType<Forms.ComboBox>().Single(control =>
            control.AccessibleName == "Масштаб календаря");
        Check(scale.Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(
            ["80%", "90%", "100%", "110%", "125%", "150%"]) && IntPreference("CalendarScale") == 100,
            "Settings expose the supported calendar scales and default to 100 percent");

        var original = settings.Bounds;
        var area = Forms.Screen.FromControl(settings).WorkingArea;
        CheckSettingsResizeHitTests(settings);
        var enlarged = new Drawing.Size(Math.Min(area.Width, original.Width + settings.LogicalToDeviceUnits(64)),
            Math.Min(area.Height, original.Height + settings.LogicalToDeviceUnits(56)));
        if (enlarged != original.Size)
        {
            Resize(enlarged);
            CheckSettingsResizeHitTests(settings);
        }
        Resize(original.Size);

        var originalEditors = TimeEditors();
        float originalFont = originalEditors[0].Font.SizeInPoints;
        var draft = LunchStartEditor();
        var originallySelected = draft.Value;
        var editedTime = new TimeOnly(12, 45);
        draft.Value = draft.Value.Date.Add(editedTime.ToTimeSpan());
        CheckTimeEditorLayout(originalEditors, originalFont);

        SelectCalendarScale(125);
        CheckTimeEditorLayout(TimeEditors(), originalFont);
        var shorter = new Drawing.Size(Math.Max(settings.MinimumSize.Width, original.Width - settings.LogicalToDeviceUnits(54)),
            Math.Max(settings.MinimumSize.Height, settings.LogicalToDeviceUnits(345)));
        Resize(shorter);
        CheckSettingsResizeHitTests(settings);
        CheckTimeEditorLayout(TimeEditors(), originalFont);
        var rowsEditor = DescendantControls(calendarTab).OfType<Forms.NumericUpDown>().Single();
        int scaledNumberWidth = settings.LogicalToDeviceUnits(78);
        Check(rowsEditor.Width >= scaledNumberWidth - 1,
            $"The number of rows stays readable in the shorter settings window (width {rowsEditor.Width}px)");

        var viewport = DescendantControls(calendarTab).OfType<Forms.Panel>().Single(panel => panel.AutoScroll);
        var save = (Forms.Control)settings.AcceptButton!;
        foreach (var editor in TimeEditors())
        {
            viewport.ScrollControlIntoView(editor);
            settings.PerformLayout();
            var input = editor.RectangleToScreen(editor.ClientRectangle);
            var viewportBounds = viewport.RectangleToScreen(viewport.ClientRectangle);
            Check(viewportBounds.Contains(input) && save.Visible &&
                settings.RectangleToScreen(settings.ClientRectangle).Contains(save.RectangleToScreen(save.ClientRectangle)),
                $"In the shorter window, '{editor.AccessibleName}' scrolls fully into view and Save remains reachable");
        }

        SelectCalendarScale(80);
        CheckTimeEditorLayout(TimeEditors(), originalFont);
        SelectCalendarScale(100);
        Resize(original.Size);
        CheckTimeEditorLayout(TimeEditors(), originalFont);
        var restoredEditor = LunchStartEditor();
        Check(IntPreference("CalendarScale") == 100 && TimeOnly.FromDateTime(restoredEditor.Value) == editedTime,
            "Resizing settings and changing the calendar scale preserves the edited lunch time");
        restoredEditor.Value = originallySelected;
        settings.Bounds = original;
        CheckSavedSettingsBounds(settings);

        Forms.DateTimePicker[] TimeEditors() => DescendantControls(calendarTab).OfType<Forms.DateTimePicker>()
            .Where(editor => editor.Visible).ToArray();

        Forms.DateTimePicker LunchStartEditor() => TimeEditors().Single(editor => editor.AccessibleName == "Начало обеда");

        int IntPreference(string property)
        {
            var preferences = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
            return (int)preferences.GetType().GetProperty(property)!.GetValue(preferences)!;
        }

        void SelectCalendarScale(int value)
        {
            var before = settings.Bounds;
            var fieldMetrics = TimeEditors().Select(editor => (editor.Size, editor.Font.SizeInPoints)).ToArray();
            scale.SelectedItem = scale.Items.Cast<object>().Single(item => item.ToString() == $"{value}%");
            settings.PerformLayout();
            Forms.Application.DoEvents();
            Check(IntPreference("CalendarScale") == value && settings.Bounds == before &&
                TimeEditors().Select(editor => (editor.Size, editor.Font.SizeInPoints)).SequenceEqual(fieldMetrics) &&
                TimeOnly.FromDateTime(LunchStartEditor().Value) == editedTime,
                $"A calendar scale of {value} percent preserves the settings bounds, control sizes, and lunch draft");
        }

        void Resize(Drawing.Size size)
        {
            var before = settings.Size;
            int left = Math.Clamp(original.Left, area.Left, Math.Max(area.Left, area.Right - size.Width));
            int top = Math.Clamp(original.Top, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
            settings.Bounds = new Drawing.Rectangle(left, top, size.Width, size.Height);
            settings.PerformLayout();
            Forms.Application.DoEvents();
            double dpiScale = settings.DeviceDpi / 96.0;
            Check(settings.Size == size && (size.Width == before.Width ||
                Math.Abs(IntPreference("SettingsWidth") - size.Width / dpiScale) <= 1) && (size.Height == before.Height ||
                Math.Abs(IntPreference("SettingsHeight") - size.Height / dpiScale) <= 1),
                $"The resized settings window stores its outer size in logical units ({size.Width}×{size.Height}px)");
        }
    }

    private static void CheckSavedSettingsBounds(Forms.Form owner)
    {
        var type = AgendaType("AgendaPreferences");
        var savedPreferences = Activator.CreateInstance(type)!;
        var monitors = Array.CreateInstance(AgendaType("AgendaMonitor"), 0);
        using var settings = MakeDialog(savedPreferences);
        var rows = DescendantControls(settings).OfType<Forms.NumericUpDown>().Single(input =>
            input.AccessibleName == "Рядов по вертикали");
        Drawing.Rectangle target = default;
        settings.Shown += (_, _) =>
        {
            var original = settings.Bounds;
            var area = Forms.Screen.FromControl(settings).WorkingArea;
            int width = Math.Min(area.Width, original.Width + settings.LogicalToDeviceUnits(42));
            int height = Math.Min(area.Height, original.Height + settings.LogicalToDeviceUnits(38));
            int left = area.Left + (original.Left == area.Left
                ? Math.Min(area.Width - width, settings.LogicalToDeviceUnits(29)) : 0);
            int top = area.Top + (original.Top == area.Top
                ? Math.Min(area.Height - height, settings.LogicalToDeviceUnits(31)) : 0);
            target = new Drawing.Rectangle(left, top, width, height);
            rows.Value = 2;
            SendSettingsMessage(settings.Handle, 0x0231, 0, 0); // WM_ENTERSIZEMOVE
            settings.Bounds = target;
            SendSettingsMessage(settings.Handle, 0x0232, 0, 0); // WM_EXITSIZEMOVE
            Check(BoundsMatch(settings.Bounds, target) && area.Contains(settings.Bounds),
                $"Moving and resizing settings keeps the new bounds inside the work area ({settings.Bounds})");
            target = settings.Bounds;
            settings.CancelButton!.PerformClick();
        };

        Check(settings.ShowDialog(owner) == Forms.DialogResult.Cancel, "The moved settings dialog can be cancelled");
        var remember = settings.GetType().GetMethod("RememberWindowGeometry", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Check((bool)remember.Invoke(settings, [savedPreferences])! &&
            (int)type.GetProperty("Rows")!.GetValue(savedPreferences)! == 1,
            "Cancelling saves the window geometry without applying the edited row count");

        var temp = Directory.CreateTempSubdirectory("agenda-settings-bounds-");
        try
        {
            var path = Path.Combine(temp.FullName, "settings.json");
            type.GetMethod("Save", BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(string)], null)!
                .Invoke(savedPreferences, [path]);
            var loaded = type.GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic, null, [typeof(string)], null)!
                .Invoke(null, [path])!;
            using var reopened = MakeDialog(loaded);
            reopened.Show();
            Forms.Application.DoEvents();
            var restored = reopened.Bounds;
            Check(BoundsMatch(restored, target),
                $"Settings reopen with the saved position and size (expected {target}, actual {restored})");
        }
        finally
        {
            temp.Delete(recursive: true);
        }

        Forms.Form MakeDialog(object preferences) => (Forms.Form)Activator.CreateInstance(
            AgendaType("AgendaSettingsDialog"), preferences, monitors)!;

        static bool BoundsMatch(Drawing.Rectangle actual, Drawing.Rectangle expected) =>
            Math.Abs(actual.Left - expected.Left) <= 1 && Math.Abs(actual.Top - expected.Top) <= 1 &&
            Math.Abs(actual.Width - expected.Width) <= 1 && Math.Abs(actual.Height - expected.Height) <= 1;
    }

    private static void CheckTimeEditorLayout(IReadOnlyCollection<Forms.DateTimePicker> editors, float font)
    {
        Check(editors.Count == 4, "All four native time controls are available");
        foreach (var editor in editors)
        {
            var parent = editor.Parent!;
            Check(Math.Abs(editor.Font.SizeInPoints - font) <= 0.1f && editor.Height >= editor.PreferredHeight &&
                parent.ClientRectangle.Contains(editor.Bounds) && editor.Bottom < parent.ClientSize.Height,
                $"'{editor.AccessibleName}' fits its full native height " +
                $"(font {editor.Font.SizeInPoints:F1}pt, height {editor.Height}px, preferred {editor.PreferredHeight}px)");
        }
    }

    private static void CheckSettingsResizeHitTests(Forms.Form settings)
    {
        if (Forms.SystemInformation.HighContrast)
            return;

        var bounds = settings.RectangleToScreen(settings.ClientRectangle);
        var topLeft = HitTest(settings.Handle, bounds.Left + 1, bounds.Top + 1);
        var bottomRight = HitTest(settings.Handle, bounds.Right - 2, bounds.Bottom - 2);
        var right = HitTest(settings.Handle, bounds.Right - 2, bounds.Top + bounds.Height / 2);
        Check(topLeft == 13 && bottomRight == 17 && right == 11,
            $"The live settings frame exposes native resize corners and right edge ({topLeft}, {bottomRight}, {right})");

        var grip = DescendantControls(settings).Single(control => control.Name == "SettingsResizeGrip");
        var gripBounds = grip.RectangleToScreen(grip.ClientRectangle);
        var save = (Forms.Control)settings.AcceptButton!;
        var saveBounds = save.RectangleToScreen(save.ClientRectangle);
        Check(grip.Visible && bounds.Contains(gripBounds) && gripBounds.Width > 4 && gripBounds.Height > 4 &&
            gripBounds.Left >= saveBounds.Right,
            "The diagonal resize grip is visible beside Save with its own footer space");
        foreach (var point in new[]
        {
            new Drawing.Point(gripBounds.Left + 1, gripBounds.Top + 1),
            new Drawing.Point(gripBounds.Left + gripBounds.Width / 2, gripBounds.Top + gripBounds.Height / 2),
            new Drawing.Point(gripBounds.Right - 2, gripBounds.Bottom - 2)
        })
        {
            Check(HitTest(grip.Handle, point.X, point.Y) == -1 && HitTest(settings.Handle, point.X, point.Y) == 17,
                $"The visible diagonal grip routes its hit at {point} to native bottom-right resize");
        }

        static nint HitTest(nint window, int x, int y)
        {
            int screenPosition = unchecked((int)((uint)(ushort)x | (uint)(ushort)y << 16));
            return SendSettingsMessage(window, 0x0084, 0, screenPosition); // WM_NCHITTEST
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern nint SendSettingsMessage(nint window, uint message, nint wParam, nint lParam);
}
