using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using static PiPlay.Tests.StandInPopout;

namespace PiPlay.Tests.Ui;

/// <summary>
/// The Popout's bar goes one chosen delay after the pointer has stopped, also after a click on one of its
/// buttons (spec 7.1). The window looks at the pointer every 100 ms, because the browser keeps the pointer's
/// messages to itself, and it counts with a timer. Both run here on the test's own time.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PopoutHideTests
{
    private const int Look = 100;

    /// <summary>
    /// The pointer brings the bar up at the top edge, wanders over the video and stops. How long after that
    /// the bar goes.
    /// </summary>
    private static int GoesAfter(StandInPopout p, int wander, Action? atTheBar = null)
    {
        var w = p.Window;
        var start = p.Now;
        w.PointerMovedOverWindowForTests(12);
        atTheBar?.Invoke();
        var due = p.Now + (int)w.IdleRestForTests.TotalMilliseconds;
        for (var look = p.Now + Look; ;)
        {
            var next = Math.Min(look, due);
            p.Pass((int)(next - p.Now));
            if (next == look)
            {
                if (p.Now - start <= wander) w.PointerMovedOverWindowForTests(200);
                look += Look;
                continue;
            }
            w.TriggerIdleTickForTests();
            w.CompleteHideFadeForTests();
            if (w.IsChromeStripCollapsedForTests) return (int)(p.Now - start) - wander;
            due = p.Now + (int)w.IdleRestForTests.TotalMilliseconds;
            Assert.True(p.Now - start < 60_000, "The bar stays for good.");
        }
    }

    [Theory]
    [InlineData(700)]
    [InlineData(1200)]
    [InlineData(2200)]
    public void The_bar_goes_one_chosen_delay_after_the_pointer_stops(int delay) => Run(p =>
    {
        _ = new WindowInteropHelper(p.Window).EnsureHandle();   // only a window with a handle looks at the pointer
        p.Window.ApplyAppearance(null, delay, stripAutoHide: true);
        foreach (var wander in new[] { 100, 300, 600, 700, 900, 1100, 1300, 1700, 2300, 5000 })
            Assert.Equal((wander, delay), (wander, GoesAfter(p, wander)));
    }, autoHide: true);

    [Fact]
    public void A_click_on_the_bar_does_not_keep_it_up_and_the_keyboard_goes_on_to_the_video() => Run(p =>
    {
        p.Window.Show();
        var pin = p.Named<ToggleButton>("PinToggle");
        void Click()
        {
            pin.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
            Assert.Same(pin, Keyboard.Focus(pin));   // as any button takes it from a click
            pin.IsChecked = pin.IsChecked != true;
        }
        Assert.Equal(1200, GoesAfter(p, 300, Click));
        Assert.True(p.Window.Topmost);
        Assert.False(p.Named<Border>("ChromeStrip").IsKeyboardFocusWithin);   // or Space would still press a Pin that nobody sees

        // Who goes there by key keeps the bar, until the keyboard goes elsewhere.
        p.Window.OnUserActivityForTests();
        Assert.Same(pin, Keyboard.Focus(pin));
        p.Window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(p.Window)!, 0, Key.Tab)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        for (var i = 0; i < 5; i++)
        {
            p.Pass(1200);
            if (i == 2) p.Window.TriggerPointerLeaveTickForTests();   // the pointer has left the window
            else p.Window.TriggerIdleTickForTests();
            p.Window.CompleteHideFadeForTests();
            Assert.True(p.HasBar);
            Assert.True(p.Window.IsIdleTimerRunningForTests);   // it goes on looking
        }
        Keyboard.ClearFocus();
        p.Pass(1200);
        p.Window.TriggerIdleTickForTests();
        p.Window.CompleteHideFadeForTests();
        Assert.False(p.HasBar);
    }, autoHide: true);

    private static ToggleButton ClickPin(StandInPopout p)
    {
        LiveWindow.Show(p.Window);
        p.Window.OnUserActivityForTests();
        var pin = p.Named<ToggleButton>("PinToggle");
        pin.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Assert.Same(pin, Keyboard.Focus(pin));
        pin.IsChecked = true;
        return pin;
    }

    [Theory]
    [InlineData(Key.K)]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.VolumeUp)]
    public void A_key_that_does_not_operate_the_bar_does_not_keep_it_after_a_click(Key key) => Run(p =>
    {
        ClickPin(p);
        LiveWindow.Press(key);
        p.Pass(1200);
        p.Window.TriggerIdleTickForTests();
        p.Window.CompleteHideFadeForTests();
        Assert.False(p.HasBar);
    }, autoHide: true);

    [Fact]
    public void A_screen_reader_can_focus_Pin_after_an_earlier_click_has_faded() => Run(p =>
    {
        var pin = ClickPin(p);
        p.Pass(1200);
        p.Window.TriggerIdleTickForTests();
        p.Window.CompleteHideFadeForTests();
        Assert.False(p.HasBar);

        p.Window.OnUserActivityForTests();
        UIElementAutomationPeer.CreatePeerForElement(pin).SetFocus();
        Assert.True(pin.IsKeyboardFocused);
        p.Pass(1200);
        p.Window.TriggerIdleTickForTests();
        p.Window.CompleteHideFadeForTests();
        Assert.True(p.HasBar);
    }, autoHide: true);

    [Fact]
    public void Screen_reader_focus_brings_back_a_faded_bar_without_a_mouse_or_key_press() => Run(p =>
    {
        LiveWindow.Show(p.Window);
        var pin = p.Named<ToggleButton>("PinToggle");
        p.Pass(1200);
        p.Window.TriggerIdleTickForTests();
        Assert.False(p.Window.IsIdleTimerRunningForTests);
        p.Window.CompleteHideFadeForTests();
        Assert.True(p.HasBar);   // the row remains while Hide the top bar is off
        Assert.False(p.Window.IsChromeStripHitTestVisibleForTests);

        UIElementAutomationPeer.CreatePeerForElement(pin).SetFocus();

        Assert.True(pin.IsKeyboardFocused);
        Assert.True(p.Window.IsChromeStripHitTestVisibleForTests);
        Assert.True(p.Window.IsIdleTimerRunningForTests);
    }, autoHide: false);

    [Fact]
    public void A_line_brings_the_bar_up_and_keeps_it_until_it_goes() => Run(p =>
    {
        _ = new WindowInteropHelper(p.Window).EnsureHandle();
        GoesAfter(p, 0);
        p.Browser.Start("mailto:someone@example.com", pressed: true);
        Assert.NotNull(p.Line);
        for (var second = 0; second < 9; second++)
        {
            p.Window.TriggerIdleTickForTests();
            p.Window.CompleteHideFadeForTests();
            p.Window.TriggerPointerLeaveTickForTests();
            p.Window.CompleteHideFadeForTests();
            Assert.True(p.HasBar);
            Assert.False(p.Window.IsWindowOpacityIdleForTests);   // nor does it get hard to read
            p.After(1_000);
        }
        p.After(1_000);
        Assert.Null(p.Line);
        Assert.True(p.Window.IsIdleTimerRunningForTests);
        p.Window.TriggerIdleTickForTests();
        p.Window.CompleteHideFadeForTests();
        Assert.False(p.HasBar);
    }, autoHide: true);
}
