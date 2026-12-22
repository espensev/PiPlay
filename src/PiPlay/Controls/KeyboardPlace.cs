using System.Windows;
using System.Windows.Input;

namespace PiPlay.Controls;

internal static class KeyboardPlace
{
    /// <summary>
    /// A control that is switched off while it works loses the keyboard, and Tab then starts over at the top
    /// of the window. From here on it gets the keyboard back once it is on again, unless that is somewhere
    /// else by then.
    /// </summary>
    public static void KeepIn(Window window)
    {
        UIElement? off = null;

        window.LostKeyboardFocus += (_, e) =>
        {
            if (e.OldFocus is UIElement { IsEnabled: false } control) WaitFor(control);
        };
        window.GotKeyboardFocus += (_, e) =>
        {
            if (!ReferenceEquals(e.NewFocus, window)) WaitFor(null);
        };

        void WaitFor(UIElement? control)
        {
            if (off is not null) off.IsEnabledChanged -= BackOn;
            off = control;
            if (off is not null) off.IsEnabledChanged += BackOn;
        }

        void BackOn(object sender, DependencyPropertyChangedEventArgs e)
        {
            WaitFor(null);
            // WPF leaves the keyboard to the window itself, or to nobody in it when a dialog opened at once.
            // While the web page or another window has it, this window is not the keyboard's source.
            if (ReferenceEquals(Keyboard.FocusedElement ?? window, window) &&
                ReferenceEquals(Keyboard.PrimaryDevice.ActiveSource, PresentationSource.FromVisual(window)))
            {
                ((UIElement)sender).Focus();
            }
        }
    }
}
