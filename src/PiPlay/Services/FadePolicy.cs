namespace PiPlay.Services;

/// <summary>
/// Pure decision logic for the Popout Player controls fade (spec 7.1). Kept free of
/// WPF types so the idle/hover state machine can be unit tested without a window. The
/// <see cref="PlayerWindow"/> feeds it live input (pointer-over, dragging, idle-timer state)
/// and animates the chrome strip based on the result.
/// </summary>
public static class FadePolicy
{
    /// <summary>The Normal fade-delay preset, in milliseconds; also the fallback for an unknown preset key.</summary>
    public const int IdleDelayMs = 1200;

    /// <summary>Delay after the pointer leaves the Popout window before controls hide, in milliseconds.</summary>
    public const int PointerLeaveDelayMs = 280;

    /// <summary>Opacity animation duration for show/hide, in milliseconds.</summary>
    public const int FadeDurationMs = 140;

    /// <summary>
    /// Height of the top-edge hover band, in DIPs, that reveals a height-collapsed chrome strip
    /// (strip auto-hide). Begins inside the 6 DIP resize perimeter so top-edge sizing
    /// stays clean while hovering just below it reveals the HUD.
    /// </summary>
    public const int TopEdgeRevealBandDip = 20;

    /// <summary>
    /// Whether the chrome strip should be hidden right now.
    /// Hiding requires fade to be enabled AND nothing keeping the controls up:
    /// the pointer is away, no drag is in progress, and the idle delay has elapsed.
    /// </summary>
    public static bool ShouldHide(bool fadeEnabled, bool isPointerOver, bool isDragging, bool idleElapsed)
    {
        if (!fadeEnabled) return false;   // fade off: controls always visible
        if (isPointerOver) return false;  // never hide under the cursor
        if (isDragging) return false;     // never hide mid-drag
        return idleElapsed;               // hide only once idle
    }
}
