using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Capture;

namespace LobbyBuddy.Windows.Tests;

// Privacy: these tests capture only the rectangle of their own topmost test window, keep it on screen
// for a very short time, and assert on a few pixel values without saving or printing any pixels.
// Desktop tests share one collection so they never run in parallel (one duplication per output at a time).
[Collection("Desktop")]
[Trait("Category", "Desktop")]
public class CaptureTests
{
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] private static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    private static readonly IntPtr PerMonitorV2 = new(-4);
    private static readonly object DpiLock = new();
    private static bool _dpiChecked;

    private static void EnsurePerMonitorV2()
    {
        lock (DpiLock)
        {
            if (_dpiChecked) return;
            SetProcessDpiAwarenessContext(PerMonitorV2); // false when already set; verified below
            Assert.True(AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), PerMonitorV2),
                "the test process must be per-monitor-v2 aware");
            _dpiChecked = true;
        }
    }

    private static Form ShowBox(Color color, Rect rect)
    {
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            TopMost = true,
            BackColor = color,
        };
        form.Show();
        // Physical pixels: the process is per-monitor-v2 aware, so Bounds are physical.
        form.Bounds = new Rectangle(rect.X, rect.Y, rect.Width, rect.Height);
        form.Refresh();
        return form;
    }

    private static (int B, int G, int R) Pixel(CapturedFrame f, int x, int y)
    {
        var bgra = f.View.Bgra;
        var i = y * f.Stride + x * 4;
        return (bgra[i], bgra[i + 1], bgra[i + 2]);
    }

    private static (int B, int G, int R) Centre(CapturedFrame f) => Pixel(f, f.Width / 2, f.Height / 2);

    private static bool Near((int B, int G, int R) p, int b, int g, int r)
        => Math.Abs(p.B - b) <= 3 && Math.Abs(p.G - g) <= 3 && Math.Abs(p.R - r) <= 3;

    private static bool IsRed((int B, int G, int R) p) => Near(p, 0, 0, 255);
    private static bool IsBlue((int B, int G, int R) p) => Near(p, 255, 0, 0);

    /// <summary>
    /// Captures until a fresh frame satisfies <paramref name="accept"/> (bounded, normally ~100 ms). The first
    /// AcquireNextFrame may time out and early frames can predate the window being composited. Each miss nudges
    /// the given forms' opacity by 1/255 so the desktop changes and a new frame is produced.
    /// </summary>
    private static CapturedFrame? CaptureUntil(DesktopDuplicationSource source, Rect rect, Func<CapturedFrame, bool> accept, params Form[] nudge)
    {
        var sw = Stopwatch.StartNew();
        var toggle = false;
        while (sw.ElapsedMilliseconds < 2500)
        {
            Application.DoEvents();
            var frame = source.Capture(rect);
            if (frame != null)
            {
                if (frame.IsFresh && accept(frame)) return frame;
                frame.Dispose();
            }
            toggle = !toggle;
            foreach (var f in nudge) { f.Opacity = toggle ? 0.996 : 1.0; f.Refresh(); }
        }
        return null;
    }

    private static string Why(DesktopDuplicationSource s) => $"last capture error: {s.LastError ?? "none"}";

    [Fact]
    public void Captures_a_window_at_physical_pixels()
    {
        EnsurePerMonitorV2();
        var window = new Rect(100, 100, 200, 200);
        var rect = new Rect(90, 90, 220, 220); // larger than the window: its corners must land exactly
        Form? red = null;
        try
        {
            red = ShowBox(Color.FromArgb(255, 0, 0), window);
            // DPI virtualization would scale the window (to ~150..450 at 150 %) and report a different DPI.
            var monitor = MonitorFromWindow(red.Handle, 2);
            Assert.Equal(0, GetDpiForMonitor(monitor, 0, out var monitorDpi, out _));
            Assert.Equal(monitorDpi, GetDpiForWindow(red.Handle));
            Assert.Equal(new Rectangle(100, 100, 200, 200), red.Bounds);

            using var source = new DesktopDuplicationSource();
            using var frame = CaptureUntil(source, rect, f => IsRed(Centre(f)), red);
            Assert.True(frame != null, Why(source));
            Assert.Equal(220, frame!.Width);
            Assert.Equal(220, frame.Height);
            // Window covers frame pixels 10..209 on both axes.
            Assert.True(IsRed(Pixel(frame, 10, 10)), "top-left inside corner");
            Assert.True(IsRed(Pixel(frame, 209, 10)), "top-right inside corner");
            Assert.True(IsRed(Pixel(frame, 10, 209)), "bottom-left inside corner");
            Assert.True(IsRed(Pixel(frame, 209, 209)), "bottom-right inside corner");
            Assert.False(IsRed(Pixel(frame, 9, 9)), "top-left outside corner");
            Assert.False(IsRed(Pixel(frame, 210, 10)), "top-right outside corner");
            Assert.False(IsRed(Pixel(frame, 9, 210)), "bottom-left outside corner");
            Assert.False(IsRed(Pixel(frame, 210, 210)), "bottom-right outside corner");
        }
        finally { red?.Close(); red?.Dispose(); }
    }

    [Fact]
    public void Excluded_window_disappears_from_capture()
    {
        // One window, one rect: visible (control: blue is captured), then excluded (red below shows again).
        EnsurePerMonitorV2();
        var rect = new Rect(100, 100, 200, 200);
        Form? red = null, blue = null;
        try
        {
            red = ShowBox(Color.FromArgb(255, 0, 0), rect);
            blue = ShowBox(Color.FromArgb(0, 0, 255), rect);
            using var source = new DesktopDuplicationSource();

            using (var visible = CaptureUntil(source, rect, f => IsBlue(Centre(f)), red, blue))
                Assert.True(visible != null, "control: the unexcluded blue window must be captured; " + Why(source));

            Assert.True(CaptureExclusion.Exclude(blue.Handle));
            using (var hidden = CaptureUntil(source, rect, f => IsRed(Centre(f)), red, blue))
                Assert.True(hidden != null, "after exclusion the red window below must show; " + Why(source));

            // Several further FRESH frames (not timeout copies) must stay red.
            var fresh = 0;
            var sw = Stopwatch.StartNew();
            var toggle = false;
            while (fresh < 5 && sw.ElapsedMilliseconds < 2500)
            {
                Application.DoEvents();
                using var frame = source.Capture(rect);
                if (frame != null && frame.IsFresh)
                {
                    fresh++;
                    Assert.True(IsRed(Centre(frame)), "excluded blue window must not reappear");
                }
                toggle = !toggle;
                red.Opacity = toggle ? 0.996 : 1.0; red.Refresh();
            }
            Assert.True(fresh >= 5, $"only {fresh} fresh frames; " + Why(source));
        }
        finally
        {
            blue?.Close(); blue?.Dispose();
            red?.Close(); red?.Dispose();
        }
    }

    [Fact]
    public void Recreates_the_device_and_keeps_capturing()
    {
        EnsurePerMonitorV2();
        var rect = new Rect(100, 100, 200, 200);
        Form? red = null;
        try
        {
            red = ShowBox(Color.FromArgb(255, 0, 0), rect);
            using var source = new DesktopDuplicationSource();
            using (var first = CaptureUntil(source, rect, f => IsRed(Centre(f)), red))
                Assert.True(first != null, Why(source));

            source.ForceRecreate(); // same size next time: a stale staging texture would be reused if kept
            using var again = CaptureUntil(source, rect, f => IsRed(Centre(f)), red);
            Assert.True(again != null, "capture after device recreation; " + Why(source));
        }
        finally { red?.Close(); red?.Dispose(); }
    }

    [Fact]
    public void A_rectangle_not_on_one_monitor_gives_no_frame_and_builds_no_device()
    {
        EnsurePerMonitorV2();
        var screen = Screen.PrimaryScreen!.Bounds; // physical pixels: the process is per-monitor-v2 aware
        var inside = new Rect(screen.X + 100, screen.Y + 100, 200, 200);
        var straddling = new Rect(screen.Right - 150, screen.Y + 100, 200, 200); // centre on the monitor, edge past it
        using var source = new DesktopDuplicationSource();

        Assert.Null(source.Capture(new Rect(0, 0, 0, 0)));
        Assert.NotNull(source.LastError);

        source.Capture(inside)?.Dispose();
        Assert.Equal(1, source.DeviceCreations);
        for (var i = 0; i < 5; i++)
        {
            Assert.Null(source.Capture(straddling));
            Assert.Contains("one monitor", source.LastError);
        }
        Assert.Equal(1, source.DeviceCreations); // no device is rebuilt for a rectangle that cannot be captured
    }

    [Fact]
    public void GameWindow_is_null_without_the_game()
    {
        Assert.SkipWhen(Process.GetProcessesByName("League of Legends").Length > 0, "The game is running.");
        Assert.Null(GameWindow.Find());
    }
}
