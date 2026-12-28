using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Drawing = System.Drawing;
using DrawingImageFormat = System.Drawing.Imaging.ImageFormat;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;

internal static partial class Program
{
    private static void CapturePublishedSettings(string executable, string directory)
    {
        Directory.CreateDirectory(directory);
        string published = Path.GetFullPath(executable);
        var previousDpi = SetThreadDpiAwarenessContext(-4); // Per-monitor aware v2
        try
        {
            (string Tab, string Mode, string File, bool Compact)[] captures =
            [
                ("panel", "light", "Agenda-Settings-Panel.png", false),
                ("panel", "dark", "Agenda-Settings-Panel-Dark.png", false),
                ("calendar", "light", "Agenda-Settings-Calendar.png", false),
                ("calendar", "light", "Agenda-Settings-Calendar-Compact.png", true),
                ("calendar", "dark", "Agenda-Settings-Calendar-Dark.png", false),
                ("conference", "light", "Agenda-Settings-Conference-Links.png", false),
                ("conference-launch", "light", "Agenda-Settings-Conference-Launch.png", false),
                ("conference", "dark", "Agenda-Settings-Conference-Links-Dark.png", false),
                ("conference-launch", "dark", "Agenda-Settings-Conference-Launch-Dark.png", false),
                ("alerts", "light", "Agenda-Settings-Alerts.png", false),
                ("alerts", "dark", "Agenda-Settings-Alerts-Dark.png", false)
            ];
            var failures = new List<Exception>();
            foreach (var (tab, mode, file, compact) in captures)
            {
                try
                {
                    CapturePublishedSettingsTab(published, tab, mode, Path.Combine(directory, file), compact);
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
            }
            if (failures.Count > 0)
                throw new AggregateException("Published settings capture checks failed.", failures);
        }
        finally
        {
            if (previousDpi != 0)
                SetThreadDpiAwarenessContext(previousDpi);
        }
    }

    private static void CapturePublishedSettingsTab(string executable, string tab, string mode, string path, bool compact)
    {
        var launch = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true
        };
        var token = Guid.NewGuid().ToString("N");
        using var ready = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset, @"Local\OfficeTools.Lifecycle.v2." + token + ".Ready");
        using var stop = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset, @"Local\OfficeTools.Lifecycle.v2." + token + ".Stop");
        using var owner = Process.GetCurrentProcess();
        launch.EnvironmentVariables["OFFICE_TOOLS_LIFECYCLE_TOKEN"] = token;
        launch.EnvironmentVariables["OFFICE_TOOLS_LAUNCHER_PID"] = owner.Id.ToString(CultureInfo.InvariantCulture);
        launch.EnvironmentVariables["OFFICE_TOOLS_LAUNCHER_START"] = owner.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
        launch.ArgumentList.Add("--preview-settings");
        launch.ArgumentList.Add(tab);
        launch.ArgumentList.Add(mode);
        if (compact)
            launch.ArgumentList.Add("compact");
        Console.WriteLine($"Opening the published {tab} tab in {mode} mode from {executable}");
        bool dark = mode == "dark";
        using var process = Process.Start(launch) ?? throw new InvalidOperationException("Could not start the published EXE.");
        nint window = 0;
        try
        {
            string? reply = process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult();
            Check(long.TryParse(reply, NumberStyles.Integer, CultureInfo.InvariantCulture, out long handle) && handle != 0,
                $"The published {tab} tab reports a window handle (received '{reply ?? "<empty>"}')");
            var candidate = (nint)handle;
            Check(GetWindowThreadProcessId(candidate, out uint windowProcess) != 0 && windowProcess == process.Id,
                $"The {tab} window belongs to the published process ({windowProcess}, expected {process.Id})");
            window = candidate;
            Check(IsWindowVisible(window), $"The published {tab} settings window is visible");

            const uint captionColorAttribute = 35;
            uint captionAccent = 0x00FF00FF; // Magenta COLORREF for this window alone.
            int accentResult = DwmSetWindowAttribute(window, captionColorAttribute, ref captionAccent, sizeof(uint));
            SetForegroundWindow(window);
            Console.WriteLine($"{tab} settings foreground {GetForegroundWindow() == window}, accent result 0x{accentResult:X8}");

            var clientOrigin = new Drawing.Point();
            Check(GetWindowRect(window, out var outer) && ClientToScreen(window, ref clientOrigin),
                $"The published {tab} settings window exposes its client geometry");
            uint dpi = GetDpiForWindow(window);
            Check(dpi > 0, $"The published {tab} dialog reports its DPI ({dpi})");
            double scale = dpi / 96.0;
            int clientTop = clientOrigin.Y - outer.Top;
            Check(clientTop >= 0 && clientTop <= Math.Ceiling(8 * scale),
                $"The {tab} title is in the client area (top inset {clientTop}px at {dpi} DPI)");

            using var bitmap = new Drawing.Bitmap(outer.Right - outer.Left, outer.Bottom - outer.Top,
                DrawingPixelFormat.Format24bppRgb);
            var headerColor = Drawing.Color.FromArgb(255, 233, 168);
            bool rendered = PrintSettingsWindow(window, bitmap);
            var headerPixel = bitmap.GetPixel((int)(bitmap.Width * 0.69), clientTop + (int)(14 * scale));
            if (!rendered || !HasPaintedContent(bitmap, dark) || !IsNearColor(headerPixel, headerColor))
            {
                // PrintWindow can report success before the custom child controls have painted.
                const uint repaintClientAndChildren = 0x0185; // INVALIDATE | ERASE | ALLCHILDREN | UPDATENOW
                RedrawWindow(window, 0, 0, repaintClientAndChildren);
                DwmFlush();
                if (GetForegroundWindow() == window)
                {
                    using var graphics = Drawing.Graphics.FromImage(bitmap);
                    graphics.CopyFromScreen(outer.Left, outer.Top, 0, 0, bitmap.Size);
                    rendered = true;
                    Console.WriteLine($"Captured the published {tab} tab from its repainted foreground window");
                }
                else
                {
                    rendered = PrintSettingsWindow(window, bitmap);
                    Console.WriteLine($"Retried capture of the published {tab} tab after repaint");
                }
            }
            Check(rendered && HasPaintedContent(bitmap, dark), $"The published {tab} capture contains painted controls");
            bitmap.Save(path, DrawingImageFormat.Png);
            CheckFill(bitmap, clientTop, scale, 0.58, 0.80, 10, 18, headerColor,
                $"The published {tab} title fills with NikaS yellow");
            var tabBackground = dark ? Drawing.Color.FromArgb(32, 38, 46) : Drawing.Color.White;
            // Five tabs span the strip; sample the blank band below the captions and above the underline.
            CheckFill(bitmap, clientTop, scale, 0.74, 0.83, 89, 94, tabBackground,
                $"The published {tab} tab area has the {mode} background");
            CheckFill(bitmap, clientTop, scale, 0.05, 0.83, 63, 67, tabBackground,
                $"Selected and unselected tabs share the {mode} background");
            CheckSelectedUnderline(bitmap, clientTop, scale, tab, mode);
            if (!compact)
                CheckPublishedSettingsControls(window, tab, dark, outer, bitmap, scale, tabBackground);
        }
        finally
        {
            if (!process.HasExited)
            {
                if (window != 0)
                    PostMessage(window, 0x0010, 0, 0); // WM_CLOSE
                if (!process.WaitForExit(3000))
                {
                    process.Kill();
                    process.WaitForExit(3000);
                }
            }
        }
    }

    private static bool PrintSettingsWindow(nint window, Drawing.Bitmap bitmap)
    {
        using var graphics = Drawing.Graphics.FromImage(bitmap);
        var deviceContext = graphics.GetHdc();
        try
        {
            const uint renderFullContent = 2;
            return PrintWindow(window, deviceContext, renderFullContent);
        }
        finally
        {
            graphics.ReleaseHdc(deviceContext);
        }
    }

    private static void CheckFill(Drawing.Bitmap bitmap, int clientTop, double scale, double startX, double endX,
        int startY, int endY, Drawing.Color expected, string description)
    {
        int left = (int)(bitmap.Width * startX);
        int right = (int)(bitmap.Width * endX);
        int top = clientTop + (int)(startY * scale);
        int bottom = clientTop + (int)(endY * scale);
        CheckFill(bitmap, Drawing.Rectangle.FromLTRB(left, top, right, bottom), expected, description);
    }

    private static void CheckFill(Drawing.Bitmap bitmap, Drawing.Rectangle region, Drawing.Color expected,
        string description)
    {
        Check(region.Width > 0 && region.Height > 0 && new Drawing.Rectangle(Drawing.Point.Empty, bitmap.Size).Contains(region),
            $"{description} has a visible sample inside the capture ({region})");
        var center = bitmap.GetPixel(region.Left + region.Width / 2, region.Top + region.Height / 2);
        int matching = 0;
        int sampled = 0;
        for (int y = region.Top; y < region.Bottom; y += 2)
        for (int x = region.Left; x < region.Right; x += 2)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (IsNearColor(pixel, expected))
                matching++;
            sampled++;
        }
        Check(sampled > 0 && matching >= 0.85 * sampled,
            $"{description} ({matching}/{sampled} pixels, center #{center.R:X2}{center.G:X2}{center.B:X2})");
    }

    private static void CheckPublishedSettingsControls(nint window, string tab, bool dark, WindowRect outer,
        Drawing.Bitmap bitmap, double scale, Drawing.Color background)
    {
        if (tab is "panel" or "calendar" or "conference" or "conference-launch" or "alerts")
        {
            // UI Automation can expose labels from inactive WinForms pages. Use the actual pixels.
            int inkPixels = 0;
            for (int y = bitmap.Height - (int)(88 * scale); y < bitmap.Height - (int)(60 * scale); y++)
            for (int x = (int)(23 * scale); x < (int)(155 * scale); x++)
            {
                if (!IsNearColor(bitmap.GetPixel(x, y), background))
                    inkPixels++;
            }
            Check(inkPixels > 20 * scale,
                $"The published {tab} tab has the expected version pixels ({inkPixels})");
        }
        if (tab != "calendar" || !dark)
            return;

        string[] fields = ["Начало рабочего дня", "Конец рабочего дня", "Начало обеда", "Конец обеда"];
        var bounds = Task.Run(() => ReadTimeFieldBounds(AutomationElement.FromHandle(window), fields))
            .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        Check(Math.Abs(bounds[0].Left - bounds[2].Left) <= 1 && Math.Abs(bounds[1].Right - bounds[3].Right) <= 1,
            "The published Dark Calendar aligns the outside edges of both time ranges");
        for (int i = 0; i < fields.Length; i++)
        {
            var edit = bounds[i];
            int width = Math.Min(edit.Width / 4, (int)Math.Ceiling(14 * scale));
            int insetX = (int)Math.Ceiling(4 * scale);
            int insetY = edit.Height / 4;
            // Use the blank portion of the editor, left of the spinner and right of the time text.
            var region = new Drawing.Rectangle(edit.Right - outer.Left - insetX - width,
                edit.Top - outer.Top + insetY, width, edit.Height - 2 * insetY);
            CheckFill(bitmap, region, Drawing.Color.FromArgb(41, 49, 58),
                $"The published Dark Calendar time field '{fields[i]}' uses the dark edit background");
        }
    }

    private static Drawing.Rectangle[] ReadTimeFieldBounds(AutomationElement dialog, IReadOnlyList<string> fields) =>
        fields.Select(name =>
        {
            var field = dialog.FindAll(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.NameProperty, name),
                    new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))
                .Cast<AutomationElement>()
                .FirstOrDefault(candidate => candidate.Current.NativeWindowHandle is 0 ||
                    IsWindowVisible(candidate.Current.NativeWindowHandle)) ??
                throw new InvalidOperationException($"The published Dark Calendar has no visible time editor '{name}'.");
            var bounds = field.Current.BoundingRectangle;
            if (bounds.IsEmpty)
                throw new InvalidOperationException($"The published Dark Calendar time editor '{name}' has no bounds.");
            return Drawing.Rectangle.FromLTRB((int)Math.Ceiling(bounds.Left), (int)Math.Ceiling(bounds.Top),
                (int)Math.Floor(bounds.Right), (int)Math.Floor(bounds.Bottom));
        }).ToArray();

    private static void CheckSelectedUnderline(Drawing.Bitmap bitmap, int clientTop, double scale, string tab, string mode)
    {
        int minWidth = (int)Math.Ceiling(32 * scale);
        int longestRun = 0;
        int underlineCenter = 0;
        int mostUnderlines = 0;
        var accent = Drawing.Color.FromArgb(245, 196, 67);
        for (int y = clientTop + (int)(80 * scale); y < clientTop + (int)(109 * scale); y++)
        {
            int run = 0;
            int underlines = 0;
            for (int x = 0; x < bitmap.Width; x++)
            {
                run = IsNearColor(bitmap.GetPixel(x, y), accent) ? run + 1 : 0;
                if (run > longestRun)
                {
                    longestRun = run;
                    underlineCenter = x - run / 2;
                }
                if (run == minWidth)
                    underlines++;
            }
            mostUnderlines = Math.Max(mostUnderlines, underlines);
        }

        int expectedIndex = tab switch
        {
            "panel" => 0,
            "calendar" => 1,
            "alerts" => 4,
            "conference" => 2,
            "conference-launch" => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(tab))
        };
        // The highlight spans one fixed-width tab. Use its rendered width because the
        // published dialog sizes the entire strip from the longest label at its DPI.
        double expectedCenter = 14 * scale + (expectedIndex + 0.5) * longestRun;
        Check(longestRun >= 100 * scale && mostUnderlines == 1 && Math.Abs(underlineCenter - expectedCenter) < 14 * scale,
            $"The published {tab} ({mode}) has one yellow underline under the expected tab " +
            $"(center {underlineCenter}px, width {longestRun}px, expected center {expectedCenter:F1}px)");
    }

    private static bool IsNearColor(Drawing.Color pixel, Drawing.Color expected) =>
        Math.Abs(pixel.R - expected.R) <= 4 && Math.Abs(pixel.G - expected.G) <= 4 && Math.Abs(pixel.B - expected.B) <= 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out WindowRect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint window, ref Drawing.Point point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref uint value, uint size);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(nint window, nint updateRect, nint updateRegion, uint flags);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmFlush();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint window, nint deviceContext, uint flags);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
