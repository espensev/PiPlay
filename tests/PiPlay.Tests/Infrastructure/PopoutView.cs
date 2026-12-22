using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace PiPlay.Tests;

/// <summary>The view button of a Popout, and a page that answers it, for tests without a browser.</summary>
internal static class PopoutView
{
    /// <summary>A mouse click, a key and a screen reader all end in this.</summary>
    public static void Press(PlayerWindow popout) =>
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement((UIElement)popout.FindName("PresentationToggle"))).Toggle();

    /// <summary>The page has opened the Focused view.</summary>
    public static void Opens(PlayerWindow popout) => popout.ApplyFocusedSurfaceActiveForTests(true);
}
