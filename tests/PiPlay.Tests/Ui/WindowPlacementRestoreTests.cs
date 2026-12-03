using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PiPlay;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// The start placement of the Source window and of the Popout Player, on the real windows. The first
/// test starts the Source window the way the app does (construct, then Show) and reads its rectangle
/// only after the dispatcher has run for a quarter of a second, so a move by another program that
/// arrives after the first show is seen. The others check the FancyZones opt-out on both windows: the
/// window carries FancyZones' property before it first shows, and only when it has a placement to
/// keep. The shown windows have no activation and no taskbar button, but they are not hidden: at
/// opacity 0 they paint black for a moment. No test shows a Popout and then runs the dispatcher: a
/// shown Popout starts its browser as soon as the dispatcher runs.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class WindowPlacementRestoreTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetPropW(IntPtr hwnd, string name);

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int hook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    // A message sent to a window of this thread, as WH_CALLWNDPROC reports it.
    [StructLayout(LayoutKind.Sequential)]
    private struct SentMessage
    {
        public IntPtr LParam, WParam;
        public uint Message;
        public IntPtr Hwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd, InsertAfter;
        public int X, Y, Cx, Cy;
        public uint Flags;
    }

    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const int WH_CALLWNDPROC = 4;
    private const uint WM_SHOWWINDOW = 0x0018, WM_WINDOWPOSCHANGING = 0x0046, SWP_SHOWWINDOW = 0x0040;

    /// <summary>
    /// The app's own start: the constructor wires the restore into SourceInitialized and Show raises
    /// it. On any desktop this fails when the restore does not put the window on the saved placement.
    /// Where another program moves new windows it also fails when that move gets through: FancyZones'
    /// arrived 52 to 68 ms after the window became visible, well inside the wait.
    /// </summary>
    [Fact]
    public void Saved_placement_holds_through_the_first_show() => StaTestThread.Invoke(() =>
    {
        var (settings, saved) = SettingsWithAPlacementOnThePrimaryDisplay();
        var window = new MainWindow(settings) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            Assert.Equal(WindowStartupLocation.Manual, window.WindowStartupLocation);

            window.Show();
            RunDispatcherFor(TimeSpan.FromMilliseconds(250));

            var hwnd = new WindowInteropHelper(window).Handle;
            Assert.True(GetWindowRect(hwnd, out var rect));
            var message = $"250 ms after the first show: window=({rect.Left}, {rect.Top}) saved=({saved.X}, {saved.Y})";
            Assert.True(Math.Abs(rect.Left - saved.X) <= 2 && Math.Abs(rect.Top - saved.Y) <= 2, message);
            Assert.Equal(saved.Width, rect.Right - rect.Left);
            Assert.Equal(saved.Height, rect.Bottom - rect.Top);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// FancyZones decides whether to move a new window when the window first shows, and skips one
    /// that already carries its moved-on-opening property. So the property has to be there before
    /// the first show, which the restore itself causes: set after the restore it is too late. Every
    /// show of a window on this thread is watched and the property is read at that moment. Needs no
    /// FancyZones and no second display.
    /// </summary>
    [Fact]
    public void Source_window_with_a_saved_placement_opts_out_of_the_FancyZones_move_before_it_first_shows() =>
        StaTestThread.Invoke(() =>
    {
        var (settings, _) = SettingsWithAPlacementOnThePrimaryDisplay();

        var marked = MarkedAtFirstShow(
            () => new MainWindow(settings) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false });

        Assert.True(marked,
            "the Source window first showed without FancyZones' moved-on-opening property, so " +
            "FancyZones is free to move it off its saved display");
    });

    /// <summary>
    /// The Popout Player restores a saved placement the same way, from SourceInitialized, and that
    /// restore is what first shows it. On a desktop where FancyZones moves new windows, a Popout
    /// without the property was moved to the display under the cursor in 24 of 195 starts.
    /// </summary>
    [Fact]
    public void Popout_with_a_saved_placement_opts_out_of_the_FancyZones_move_before_it_first_shows() =>
        StaTestThread.Invoke(() =>
    {
        var (_, saved) = SettingsWithAPlacementOnThePrimaryDisplay();

        var marked = MarkedAtFirstShow(
            () => NewPopout(saved, opacity: 0, showActivated: false, showInTaskbar: false));

        Assert.True(marked,
            "the Popout first showed without FancyZones' moved-on-opening property, so FancyZones " +
            "is free to move it off its saved display");
    });

    /// <summary>
    /// With nothing to keep, PiPlay leaves the choice of display to FancyZones. The window is never
    /// shown here, so only PiPlay could have set the property.
    /// </summary>
    [Fact]
    public void Source_window_without_a_saved_placement_does_not_opt_out() => StaTestThread.Invoke(() =>
    {
        var window = new MainWindow(new AppSettings());
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            Assert.Equal(IntPtr.Zero,
                GetPropW(hwnd, WindowPlacementService.FancyZonesMovedOnOpeningProperty));
        }
        finally
        {
            try { window.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });

    /// <summary>
    /// A Popout that opens without a placement (the first one, before any is saved) is centered and
    /// left to FancyZones. It is never shown here, so only PiPlay could have set the property.
    /// </summary>
    [Fact]
    public void Popout_without_a_saved_placement_does_not_opt_out() => StaTestThread.Invoke(() =>
    {
        var window = NewPopout(placement: null);
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            Assert.Equal(IntPtr.Zero,
                GetPropW(hwnd, WindowPlacementService.FancyZonesMovedOnOpeningProperty));
        }
        finally
        {
            try { window.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });

    // The environment is only used once the Popout is loaded, which needs the dispatcher to run.
    private static PlayerWindow NewPopout(
        PlacementData? placement, double opacity = 1, bool showActivated = true, bool showInTaskbar = true) =>
        new(environment: null!, url: "about:blank", topmost: false, placement: placement,
            defaultWidth: PlayerWindow.DefaultWidth, defaultHeight: PlayerWindow.DefaultHeight)
        {
            Opacity = opacity,
            ShowActivated = showActivated,
            ShowInTaskbar = showInTaskbar,
        };

    /// <summary>
    /// Creates the window's handle, which runs its start placement, and says whether FancyZones'
    /// property was on the window at the moment it first showed. Every show of a window on this
    /// thread is watched, so the answer is taken at the first show, not afterwards.
    /// </summary>
    private static bool MarkedAtFirstShow(Func<Window> create)
    {
        var shows = new List<(IntPtr Hwnd, bool Marked)>();
        HookProc watch = (code, wParam, lParam) =>
        {
            if (code >= 0)
            {
                var sent = Marshal.PtrToStructure<SentMessage>(lParam);
                var showing = sent.Message == WM_SHOWWINDOW && sent.WParam != IntPtr.Zero
                    || sent.Message == WM_WINDOWPOSCHANGING
                       && (Marshal.PtrToStructure<WindowPos>(sent.LParam).Flags & SWP_SHOWWINDOW) != 0;
                if (showing)
                {
                    shows.Add((sent.Hwnd,
                        GetPropW(sent.Hwnd, WindowPlacementService.FancyZonesMovedOnOpeningProperty) != IntPtr.Zero));
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        };
        var hook = SetWindowsHookExW(WH_CALLWNDPROC, watch, IntPtr.Zero, GetCurrentThreadId());
        Assert.NotEqual(IntPtr.Zero, hook);
        Window? window = null;
        try
        {
            window = create();
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            if (!shows.Any(s => s.Hwnd == hwnd)) window.Show();   // if the restore did not show it

            Assert.Contains(shows, s => s.Hwnd == hwnd);
            return shows.First(s => s.Hwnd == hwnd).Marked;
        }
        finally
        {
            UnhookWindowsHookEx(hook);
            GC.KeepAlive(watch);
            window?.Close();
        }
    }

    // Lets posted work, another program's move included, reach the window before the test looks.
    private static void RunDispatcherFor(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = time };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static (AppSettings Settings, PlacementData Saved) SettingsWithAPlacementOnThePrimaryDisplay()
    {
        var primary = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        Assert.True(GetMonitorInfoW(MonitorFromPoint(new Point(0, 0), MONITOR_DEFAULTTOPRIMARY), ref primary));
        // A new window's scale, from a throwaway window; the CI runner's display is 1024 x 768 at 100%.
        var probe = new System.Windows.Window();
        var scale = GetDpiForWindow(new WindowInteropHelper(probe).EnsureHandle()) / 96.0;
        probe.Close();

        // A saved placement that fits this display: never smaller than the Source window's minimum
        // (760 x 480 DIP), never larger than the work area.
        var workWidth = primary.Work.Right - primary.Work.Left;
        var workHeight = primary.Work.Bottom - primary.Work.Top;
        int width = (int)Math.Max(Math.Ceiling(760 * scale), Math.Min(1241, workWidth - 200));
        int height = (int)Math.Max(Math.Ceiling(480 * scale), Math.Min(881, workHeight - 200));
        int x = primary.Work.Left + Math.Max(0, Math.Min(682, (workWidth - width) / 2));
        int y = primary.Work.Top + Math.Max(0, Math.Min(1050, (workHeight - height) / 2));

        var settings = new AppSettings();
        var saved = settings.MainWindow.Placement = new PlacementData
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
            MonitorDeviceName = primary.Device,
            MonitorWorkArea = new RectData
            {
                X = primary.Work.Left,
                Y = primary.Work.Top,
                Width = workWidth,
                Height = workHeight,
            },
            DpiScale = scale,
        };
        return (settings, saved);
    }
}
