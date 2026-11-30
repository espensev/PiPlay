using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PiPlay;
using PiPlay.Models;

namespace PiPlay.Tests;

/// <summary>
/// A saved window placement must hold through the window's first show. Windows resolves any position
/// given before a first show against the display the user is on at that moment, so on a multi-display
/// desktop the Source window came back a display width away (or centred on another display) whenever
/// the user was not on the saved display. Measured on a five-display desktop with the cursor on the
/// display to the left: 0 of 16 starts landed on the saved display. After the first show a screen
/// position always holds. The window here is the real one, started the way the app starts it, shown
/// invisible: opacity 0, no activation, no taskbar button.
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
    /// Can be red before the fix only while the user is on another display than the saved one; after
    /// the fix it must be green wherever the user is, which is what it guards.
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

        // The app's own start: the constructor wires the restore into SourceInitialized, Show comes
        // next, and the placement is re-applied on the same turn.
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
