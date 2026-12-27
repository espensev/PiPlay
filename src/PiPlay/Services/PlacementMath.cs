using PiPlay.Models;

namespace PiPlay.Services;

/// <summary>Integer pixel rectangle (Left/Top inclusive bounds; Width/Height derived from Right/Bottom).</summary>
public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>
/// Pure placement geometry, extracted from <see cref="WindowPlacementService"/> so the
/// "never restore a window off-screen" clamp (spec 16.4) is unit-testable
/// without a live <see cref="System.Windows.Window"/> or monitor enumeration.
/// </summary>
public static class PlacementMath
{
    // Center on the owner, then keep the entire dialog inside its monitor's work area.
    // The launch size and margin are in DIPs. Both input rectangles are in screen pixels.
    internal static RectI SettingsBounds(RectI owner, RectI work, double scale, double widthDip, double heightDip)
    {
        var maxHeightDip = Math.Max(420, work.Height / scale - 48);
        var width = (int)Math.Round(widthDip * scale);
        var height = (int)Math.Round(Math.Min(heightDip, maxHeightDip) * scale);
        var left = owner.Left + (owner.Width - width) / 2;
        var top = owner.Top + (owner.Height - height) / 2;
        return Clamp(new RectI(left, top, left + width, top + height), work);
    }

    /// <summary>Clamp <paramref name="r"/> into <paramref name="work"/>: shrink to fit, then keep fully on-screen.</summary>
    public static RectI Clamp(RectI r, RectI work)
    {
        var w = Math.Min(r.Width, work.Width);
        var h = Math.Min(r.Height, work.Height);

        var x = r.Left;
        var y = r.Top;
        if (x < work.Left) x = work.Left;
        if (y < work.Top) y = work.Top;
        if (x + w > work.Right) x = work.Right - w;
        if (y + h > work.Bottom) y = work.Bottom - h;

        return new RectI(x, y, x + w, y + h);
    }

    /// <summary>
    /// WM_GETMINMAXINFO maximized position and size that make a maximized window cover exactly the
    /// monitor it maximizes onto (the Popout's full-monitor Expand). Windows reads both values in
    /// primary-monitor terms: the position is relative to the monitor origin, and a size that covers
    /// the primary monitor on both axes is adjusted by (actual monitor - primary monitor) before use,
    /// while a smaller size is used as-is (MINMAXINFO remarks). Writing the primary size therefore
    /// lands exactly on whichever monitor Windows picks. A monitor's own size would overshoot on a
    /// secondary larger than the primary, and on a smaller one it would be used as-is even when
    /// Windows maximizes onto a different monitor than the one looked up.
    /// </summary>
    public static (int X, int Y, int Width, int Height) FullMonitorMaximize(RectI primary) =>
        (0, 0, primary.Width, primary.Height);

    /// <summary>
    /// Raise a saved placement's size up to a minimum expressed in device-independent pixels (DIP),
    /// using the placement's own DPI scale to convert — placement bounds are physical pixels, the
    /// minimums are DIP (spec 10.1 / 16.1). Position, monitor identity, and maximized state are
    /// preserved. Used so a saved sub-minimum placement restores at least at the minimum instead
    /// of opening unusably small.
    /// A non-positive saved DPI scale is treated as 1.0 (older/partial data must not zero the floor).
    /// </summary>
    public static PlacementData EnsureMinSize(PlacementData data, int minWidthDip, int minHeightDip)
    {
        var scale = data.DpiScale > 0 && double.IsFinite(data.DpiScale) ? data.DpiScale : 1.0;
        var minWidthPx = (int)Math.Ceiling(minWidthDip * scale);
        var minHeightPx = (int)Math.Ceiling(minHeightDip * scale);

        return new PlacementData
        {
            X = data.X,
            Y = data.Y,
            Width = Math.Max(data.Width, minWidthPx),
            Height = Math.Max(data.Height, minHeightPx),
            Maximized = data.Maximized,
            MonitorDeviceName = data.MonitorDeviceName,
            MonitorWorkArea = data.MonitorWorkArea,
            DpiScale = data.DpiScale,
        };
    }

    /// <summary>
    /// Normalize a captured placement for use as the NEXT launch state: closing
    /// an expanded popout must not make the next popout LAUNCH expanded — expansion is a per-session
    /// viewing posture, not a saved layout. Only the flag is dropped; the captured bounds are
    /// already the prior NORMAL rectangle (Win32 rcNormalPosition), so the next popout opens there.
    /// </summary>
    public static PlacementData? ForNextLaunch(PlacementData? data)
    {
        if (data is null) return null;
        return new PlacementData
        {
            X = data.X,
            Y = data.Y,
            Width = data.Width,
            Height = data.Height,
            Maximized = false,
            MonitorDeviceName = data.MonitorDeviceName,
            // Deep copy: the result must not alias the saved
            // input — PlacementData is mutable, and a shared RectData would let one consumer's
            // edit silently rewrite the other's snapshot.
            MonitorWorkArea = data.MonitorWorkArea is null
                ? null
                : new RectData
                {
                    X = data.MonitorWorkArea.X,
                    Y = data.MonitorWorkArea.Y,
                    Width = data.MonitorWorkArea.Width,
                    Height = data.MonitorWorkArea.Height,
                },
            DpiScale = data.DpiScale,
        };
    }

    /// <summary>
    /// Convert Win32 workspace coordinates (<c>WINDOWPLACEMENT.rcNormalPosition</c>) to virtual-screen
    /// coordinates. Workspace coordinates have origin at the monitor's work-area top-left, so a top- or
    /// left-docked taskbar offsets them from virtual-screen coordinates by <c>(work - monitor)</c>.
    /// </summary>
    public static RectI WorkspaceToScreen(RectI workspace, RectI monitor, RectI work)
    {
        var dx = work.Left - monitor.Left;
        var dy = work.Top - monitor.Top;
        return new RectI(
            workspace.Left + dx,
            workspace.Top + dy,
            workspace.Right + dx,
            workspace.Bottom + dy);
    }

    /// <summary>
    /// Convert virtual-screen coordinates back to Win32 workspace coordinates for
    /// <c>SetWindowPlacement</c>'s <c>rcNormalPosition</c>.
    /// </summary>
    public static RectI ScreenToWorkspace(RectI screen, RectI monitor, RectI work)
    {
        var dx = monitor.Left - work.Left;
        var dy = monitor.Top - work.Top;
        return new RectI(
            screen.Left + dx,
            screen.Top + dy,
            screen.Right + dx,
            screen.Bottom + dy);
    }

    /// <summary>
    /// Convert physical-pixel placement dimensions to device-independent pixels (DIP) using the
    /// placement's saved DPI scale. Non-positive or non-finite scales fall back to 1.0.
    /// </summary>
    public static (int Width, int Height) ToDipSize(PlacementData data)
    {
        var scale = data.DpiScale > 0 && double.IsFinite(data.DpiScale) ? data.DpiScale : 1.0;
        return ((int)Math.Round(data.Width / scale), (int)Math.Round(data.Height / scale));
    }
}
