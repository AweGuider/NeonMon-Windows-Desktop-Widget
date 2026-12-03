using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NeonMon.UI;

// Records how each pulse window looks to Windows at one moment, to explain a pulse that is enabled but not seen:
// off every monitor, under another window, overlapping another pulse, or a failed redraw. Runs only when asked.
internal static class VisibilityDiagnostics
{
    private const int GwlExStyle = -20;
    private const uint GwHwndPrev = 3;
    private const long WsExTopmost = 0x00000008;
    private const long WsExTransparent = 0x00000020;
    private const long WsExLayered = 0x00080000;
    private const int DwmwaCloaked = 14;
    private const long MaxLogBytes = 1_000_000;

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonMon", "diagnostics.log");

    // Windows' own shell windows are worth naming, since they explain a covered pulse and say nothing about the user.
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "StartMenuExperienceHost", "ShellExperienceHost", "SearchHost", "TextInputHost", "LockApp", "Taskmgr"
    };

    public static string Monitors()
    {
        var text = new StringBuilder();
        foreach (var screen in Screen.AllScreens)
        {
            text.AppendLine($"{screen.DeviceName}{(screen.Primary ? " (primary)" : "")} bounds {Format(screen.Bounds)} work {Format(screen.WorkingArea)} scale {Scale(screen)}%");
        }

        return text.ToString();
    }

    public static uint GuiResources(nint process, uint flags) => GetGuiResources(process, flags);

    public static string Pulses(IReadOnlyList<(WidgetForm Form, string Name)> pulses)
    {
        var text = new StringBuilder();
        text.AppendLine($"foreground {Describe(GetForegroundWindow())}");
        var pulseWindows = pulses.Where(pulse => pulse.Form.IsHandleCreated)
            .ToDictionary(pulse => pulse.Form.Handle, pulse => pulse.Name);
        foreach (var (form, name) in pulses)
        {
            if (!form.IsHandleCreated)
            {
                text.AppendLine($"{name}: enabled {form.Settings.Enabled}, no window yet");
                continue;
            }

            var handle = form.Handle;
            GetWindowRect(handle, out var rect);
            var actual = rect.ToRectangle();
            var exStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
            text.AppendLine($"{name}: enabled {form.Settings.Enabled} visible {form.Visible} shown-to-windows {IsWindowVisible(handle)} "
                + $"cloaked {IsCloaked(handle)} topmost {(exStyle & WsExTopmost) != 0} state {form.State} animating {form.Animating} dpi {form.DeviceDpi}");
            text.AppendLine($"  bounds {Format(actual)} expected {Format(form.ExpectedBounds)} on-monitor {OnMonitorPercent(actual)}% "
                + $"dock {form.Settings.DockEdge} offset {form.Settings.DockOffset:0.000} follow-mouse {form.Settings.FollowMouse} "
                + $"screen {form.DockScreen.DeviceName} work {Format(form.DockScreen.WorkingArea)}");
            text.AppendLine($"  redraw failures {form.RenderFailures}"
                + (form.LastRenderFailure is { } failed ? $", last error {form.LastRenderError} at {failed:HH:mm:ss}" : ""));

            var overlapping = pulses.Where(other => !ReferenceEquals(other.Form, form) && other.Form.Visible && other.Form.IsHandleCreated
                    && GetWindowRect(other.Form.Handle, out var otherRect) && otherRect.ToRectangle().IntersectsWith(actual))
                .Select(other => other.Name)
                .ToList();
            if (overlapping.Count > 0)
            {
                text.AppendLine($"  overlaps {string.Join(", ", overlapping)}");
            }

            foreach (var above in WindowsAbove(handle, actual, pulseWindows))
            {
                text.AppendLine($"  under {above}");
            }
        }

        return text.ToString();
    }

    public static bool Save(string snapshot)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes)
            {
                File.Move(LogPath, Path.ChangeExtension(LogPath, ".old.log"), true);
            }

            File.AppendAllText(LogPath, snapshot + Environment.NewLine);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Visible windows higher in the z-order whose rectangles cover part of this one, nearest first.
    private static IEnumerable<string> WindowsAbove(nint handle, Rectangle bounds, Dictionary<nint, string> pulseWindows)
    {
        var found = 0;
        var window = GetWindow(handle, GwHwndPrev);
        for (var steps = 0; window != nint.Zero && steps < 5000 && found < 12; steps++, window = GetWindow(window, GwHwndPrev))
        {
            if (!IsWindowVisible(window) || IsCloaked(window) || !GetWindowRect(window, out var rect))
            {
                continue;
            }

            var area = Rectangle.Intersect(rect.ToRectangle(), bounds);
            if (area.Width <= 0 || area.Height <= 0)
            {
                continue;
            }

            found++;
            var exStyle = GetWindowLongPtr(window, GwlExStyle).ToInt64();
            var flags = string.Concat((exStyle & WsExTopmost) != 0 ? " topmost" : "", (exStyle & WsExLayered) != 0 ? " layered" : "",
                (exStyle & WsExTransparent) != 0 ? " click-through" : "");
            var who = pulseWindows.TryGetValue(window, out var pulseName) ? pulseName : Describe(window);
            yield return $"{who}{flags} covering {area.Width}x{area.Height}";
        }
    }

    private static string Describe(nint window)
    {
        if (window == nint.Zero)
        {
            return "(none)";
        }

        GetWindowThreadProcessId(window, out var processId);
        string processName;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            processName = process.ProcessName;
        }
        catch
        {
            return "another app";
        }

        return ShellProcesses.Contains(processName) ? $"Windows ({processName})"
            : processId == Environment.ProcessId ? "NeonMon" : "another app";
    }

    private static int Scale(Screen screen)
    {
        var center = new NativePoint { X = screen.Bounds.X + screen.Bounds.Width / 2, Y = screen.Bounds.Y + screen.Bounds.Height / 2 };
        return GetDpiForMonitor(MonitorFromPoint(center, 2), 0, out var dpi, out _) == 0 ? (int)Math.Round(dpi / 0.96) : 0;
    }

    private static int OnMonitorPercent(Rectangle bounds)
    {
        var total = (long)bounds.Width * bounds.Height;
        if (total <= 0)
        {
            return 0;
        }

        var covered = Screen.AllScreens.Select(screen => Rectangle.Intersect(screen.Bounds, bounds))
            .Sum(area => (long)Math.Max(0, area.Width) * Math.Max(0, area.Height));
        return (int)Math.Min(100, covered * 100 / total);
    }

    private static bool IsCloaked(nint window) =>
        DwmGetWindowAttribute(window, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static string Format(Rectangle rectangle) => $"{rectangle.X},{rectangle.Y} {rectangle.Width}x{rectangle.Height}";

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
