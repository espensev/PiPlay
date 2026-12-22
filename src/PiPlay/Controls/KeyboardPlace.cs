using System.Windows;
using System.Windows.Input;

namespace PiPlay.Controls;

internal static class KeyboardPlace
{
    /// <summary>
    /// A control that goes off while it works, or behind the dialog it opened, loses the keyboard, and Tab then
    /// starts over at the top of the window. From here on it gets the keyboard back when it is on again,
    /// unless that is somewhere else by then.
    /// </summary>
    public static void KeepIn(Window window)
    {
        UIElement? place = null;

        void Remember(UIElement? control)
        {
            if (place is not null) place.IsEnabledChanged -= Switched;
            place = control;
            if (place is not null) place.IsEnabledChanged += Switched;
        }

        void Switched(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!place!.IsEnabled) return;
            // WPF leaves the keyboard to the window itself, or to nobody in it when a dialog was open. While the
            // web page or another window has it, this window is not the keyboard's source.
            if (ReferenceEquals(Keyboard.FocusedElement ?? window, window) &&
                ReferenceEquals(Keyboard.PrimaryDevice.ActiveSource, PresentationSource.FromVisual(window)))
            {
                place.Focus();
            }
            else Remember(null);
        }

        window.GotKeyboardFocus += (_, e) =>
        {
            if (!ReferenceEquals(e.NewFocus, window)) Remember(e.NewFocus as UIElement);
        };
        // Given to the window while the control was on: Escape in the address box, for one.
        window.LostKeyboardFocus += (_, e) =>
        {
            if (ReferenceEquals(e.NewFocus, window) && place is { IsEnabled: true }) Remember(null);
        };
    }
}
