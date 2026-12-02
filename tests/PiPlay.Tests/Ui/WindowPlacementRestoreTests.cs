using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PiPlay;
using PiPlay.Models;

namespace PiPlay.Tests;

/// <summary>
/// The saved placement and its re-apply after the first show, on the real window. What this guards
/// is narrow. The Manual start location is asserted directly. The re-apply is checked only on a
/// desktop where another program moves new windows, and there in about every second run. The order
/// is not the app's: the handle is created before Show, and the dispatcher runs to idle between Show
/// and the re-apply, so a move by another program can land first and be undone. The app re-applies
/// on the same turn as Show, before such a move, and its call in App.xaml.cs is not covered
/// (docs/reviews/review-2026-12-02-v0-16-releases.md, M-2). The window is shown without activation
/// but not hidden: at opacity 0 it paints black for a moment and has a taskbar button.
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

    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    /// <summary>
    /// Can be red only on a desktop where another program moves new windows, and only while the
    /// cursor is on another display than the saved one. On a single display, as on the CI runner, it
    /// passes with or without the re-apply.
    /// </summary>
    [Fact]
    public void Saved_placement_holds_through_the_first_show() => StaTestThread.Invoke(() =>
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

        // The constructor wires the restore into SourceInitialized, which EnsureHandle raises here
        // and Show raises in the app. Unlike the app, the dispatcher runs to idle before the re-apply.
        var window = new MainWindow(settings) { Opacity = 0, ShowActivated = false };
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        try
        {
            Assert.Equal(WindowStartupLocation.Manual, window.WindowStartupLocation);

            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            window.RestorePlacementAfterShow();

            Assert.True(GetWindowRect(hwnd, out var rect));
            var message = $"after the first show: window=({rect.Left}, {rect.Top}) saved=({saved.X}, {saved.Y})";
            Assert.True(Math.Abs(rect.Left - saved.X) <= 2 && Math.Abs(rect.Top - saved.Y) <= 2, message);
            Assert.Equal(saved.Width, rect.Right - rect.Left);
            Assert.Equal(saved.Height, rect.Bottom - rect.Top);
        }
        finally
        {
            window.Close();
        }
    });
}
