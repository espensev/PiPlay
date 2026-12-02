using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>
/// Saves/restores native window placement and clamps a window to a visible monitor work
/// area when the monitor layout changes (spec 16.4).
/// Uses Win32 placement APIs directly (pixel coordinates) so it is correct under
/// PerMonitor V2 DPI without any extra dependency. PiPlay never restores a window
/// fully off-screen.
/// </summary>
public static class WindowPlacementService
{
    /// <summary>Capture the window's normal-position bounds and the monitor it lives on.</summary>
    public static PlacementData? TryCapture(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return null;

            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref wp)) return null;

            var workspace = ToRectI(wp.rcNormalPosition);
            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var hasMonitor = TryGetMonitorInfo(monitor, out var mi);
            var screen = hasMonitor
                ? PlacementMath.WorkspaceToScreen(workspace, ToRectI(mi.rcMonitor), ToRectI(mi.rcWork))
                : workspace;

            var data = new PlacementData
            {
                X = screen.Left,
                Y = screen.Top,
                Width = screen.Width,
                Height = screen.Height,
                Maximized = wp.showCmd == SW_SHOWMAXIMIZED,
                DpiScale = GetDpiScaleSafe(window),
            };

            if (hasMonitor)
            {
                data.MonitorDeviceName = mi.szDevice;
                data.MonitorWorkArea = ToRectData(mi.rcWork);
            }
            return data;
        }
        catch (Exception ex)
        {
            Log.Error("Failed to capture window placement.", ex);
            return null;
        }
    }

    /// <summary>Restore placement, clamped to a currently-visible monitor work area.</summary>
    public static void Restore(Window window, PlacementData? data)
    {
        if (data is null || data.Width <= 0 || data.Height <= 0) return;
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();

            var (monitorRect, workRect) = ResolveMonitorBounds(data);
            var target = new RectI(
                data.X,
                data.Y,
                data.X + data.Width,
                data.Y + data.Height);
            var clamped = PlacementMath.Clamp(target, workRect);
            var workspace = PlacementMath.ScreenToWorkspace(clamped, monitorRect, workRect);

            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            GetWindowPlacement(hwnd, ref wp); // seed with current values
            wp.rcNormalPosition = ToRect(workspace);
            wp.showCmd = data.Maximized ? SW_SHOWMAXIMIZED : SW_SHOWNORMAL;
            wp.flags = 0;
            SetPlacementAtTargetDpi(() => GetDpiForWindow(hwnd), () => SetWindowPlacement(hwnd, ref wp));
        }
        catch (Exception ex)
        {
            Log.Error("Failed to restore window placement.", ex);
        }
    }

    /// <summary>The window property PowerToys FancyZones sets on a window it has moved on opening.</summary>
    internal const string FancyZonesMovedOnOpeningProperty = "FancyZones_MovedOnOpening";

    /// <summary>
    /// Keep PowerToys FancyZones from moving this window when it first shows. With its "Move newly
    /// created windows to the current active monitor" option on, FancyZones moves a new window to the
    /// display under the cursor just after the first show, which undoes a restored placement. It
    /// leaves alone a window that already carries the property it sets on the windows it has moved
    /// (PowerToys, FancyZonesLib/FancyZones.cpp, WindowCreated). Call this before the window first
    /// shows; <see cref="Restore"/> shows it. Zone snapping and "last known zone" are not affected.
    /// The name is FancyZones' own, not a documented interface: if it changes, this stops helping and
    /// the window is moved as before (spec 16.4).
    /// </summary>
    public static bool SkipFancyZonesMoveOnOpening(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return hwnd != IntPtr.Zero && SetProp(hwnd, FancyZonesMovedOnOpeningProperty, new IntPtr(1));
    }

    /// <summary>
    /// Put a shown window back on its saved placement, in screen coordinates. The app calls it right
    /// after the first Show, where it has no observed effect: <see cref="Restore"/> has already put
    /// the window at the saved position. It does not stop a later move. A program that moves new
    /// windows (seen with PowerToys FancyZones) does so about 50 ms after the first show, after this
    /// call has returned (spec 24, start placement).
    /// </summary>
    public static void Reassert(Window window, PlacementData? data)
    {
        if (data is null || data.Width <= 0 || data.Height <= 0) return;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var (_, workRect) = ResolveMonitorBounds(data);
            var target = new RectI(
                data.X,
                data.Y,
                data.X + data.Width,
                data.Y + data.Height);
            var clamped = PlacementMath.Clamp(target, workRect);

            // A window already maximized on the saved display is where it belongs.
            var zoomed = IsZoomed(hwnd);
            if (zoomed && data.Maximized)
            {
                var bounds = ToRect(clamped);
                if (MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST) ==
                    MonitorFromRect(ref bounds, MONITOR_DEFAULTTONEAREST)) return;
            }
            if (zoomed) ShowWindow(hwnd, SW_RESTORE);

            // Through the DPI helper for the reason Restore gives: a display with another DPI scales
            // the rect on the first move, and the window is at the target DPI for the second.
            SetPlacementAtTargetDpi(() => GetDpiForWindow(hwnd), () =>
                SetWindowPos(hwnd, IntPtr.Zero, clamped.Left, clamped.Top, clamped.Width, clamped.Height,
                    SWP_NOZORDER | SWP_NOACTIVATE));
            if (data.Maximized) ShowWindow(hwnd, SW_SHOWMAXIMIZED);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to re-apply the window placement after the first show.", ex);
        }
    }

    /// <summary>
    /// Saved bounds are physical pixels, but the HWND is created at the primary monitor's DPI. When
    /// the placement lands on a monitor with another DPI, Windows sends WM_DPICHANGED and WPF applies
    /// the suggested rect scaled by the DPI ratio (HwndTarget.OnDpiChanged), so a saved 1280x720 on a
    /// 150% monitor would come back near 1920x1080. The window is at the target DPI after the first
    /// call, so one repeat lands the saved rect unscaled.
    /// </summary>
    private static bool SetPlacementAtTargetDpi(Func<uint> getDpi, Func<bool> setPlacement)
    {
        var dpiBefore = getDpi();
        var placed = setPlacement();
        if (!placed) return false;

        var dpiAfter = getDpi();
        if (dpiBefore == 0 || dpiAfter == 0 || dpiAfter == dpiBefore) return true;
        return setPlacement();
    }

    internal static bool SetPlacementAtTargetDpiForTests(Func<uint> getDpi, Func<bool> setPlacement) =>
        SetPlacementAtTargetDpi(getDpi, setPlacement);

    private static (RectI Monitor, RectI Work) ResolveMonitorBounds(PlacementData data)
    {
        var monitors = EnumerateMonitors();

        // Prefer the saved monitor if it is still present (spec 16.4).
        if (!string.IsNullOrEmpty(data.MonitorDeviceName))
        {
            foreach (var m in monitors)
                if (string.Equals(m.szDevice, data.MonitorDeviceName, StringComparison.Ordinal))
                    return (ToRectI(m.rcMonitor), ToRectI(m.rcWork));
        }

        // Otherwise the nearest monitor to the saved rectangle.
        var target = new RECT
        {
            Left = data.X,
            Top = data.Y,
            Right = data.X + data.Width,
            Bottom = data.Y + data.Height,
        };
        var hmon = MonitorFromRect(ref target, MONITOR_DEFAULTTONEAREST);
        if (TryGetMonitorInfo(hmon, out var mi))
            return (ToRectI(mi.rcMonitor), ToRectI(mi.rcWork));

        if (data.MonitorWorkArea is { } w)
        {
            var fallback = new RectI(w.X, w.Y, w.X + w.Width, w.Y + w.Height);
            return (fallback, fallback);
        }

        var defaultBounds = new RectI(0, 0, 1920, 1080);
        return (defaultBounds, defaultBounds);
    }

    private static RectI ToRectI(RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    private static RECT ToRect(RectI r) => new()
    {
        Left = r.Left,
        Top = r.Top,
        Right = r.Right,
        Bottom = r.Bottom,
    };

    private static List<MONITORINFOEX> EnumerateMonitors()
    {
        var list = new List<MONITORINFOEX>();
        bool Callback(IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data)
        {
            if (TryGetMonitorInfo(hMon, out var mi)) list.Add(mi);
            return true;
        }
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Callback, IntPtr.Zero);
        return list;
    }

    private static bool TryGetMonitorInfo(IntPtr monitor, out MONITORINFOEX info)
    {
        info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info);
    }

    private static RectData ToRectData(RECT r) => new()
    {
        X = r.Left,
        Y = r.Top,
        Width = r.Right - r.Left,
        Height = r.Bottom - r.Top,
    };

    private static double GetDpiScaleSafe(Window window)
    {
        try { return VisualTreeHelper.GetDpi(window).DpiScaleX; }
        catch { return 1.0; }
    }

    // --- Win32 interop ---

    private const int SW_SHOWNORMAL = 1;
    private const int SW_SHOWMAXIMIZED = 3;
    private const int SW_RESTORE = 9;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT lprc, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "SetPropW", CharSet = CharSet.Unicode)]
    private static extern bool SetProp(IntPtr hWnd, string lpString, IntPtr hData);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
}
