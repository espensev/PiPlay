using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace PiPlay.Tests;

/// <summary>Input raised on real elements without a window on the desktop.</summary>
internal static class UiInput
{
    /// <summary>A window that is never made visible, so elements get a presentation source and layout.</summary>
    public static HwndSource Hidden(Visual? root = null)
    {
        var source = new HwndSource(new HwndSourceParameters("PiPlay test") { Width = 800, Height = 900, WindowStyle = 0 });
        if (root is not null)
        {
            source.RootVisual = root;
            ((UIElement)root).UpdateLayout();
        }
        return source;
    }

    [DllImport("user32")] private static extern bool SetKeyboardState(byte[] keys);

    /// <summary>This key alone. WPF asks Windows for Ctrl, Shift and Alt, and someone may be typing in another window.</summary>
    public static bool Press(UIElement target, Key key, PresentationSource source, bool repeat = false)
    {
        SetKeyboardState(new byte[256]);   // for this thread only
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        // Only the input system can say a key is repeating.
        if (repeat)
            typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(args, [true]);
        target.RaiseEvent(args);
        if (args.Handled) return true;
        args.RoutedEvent = Keyboard.KeyDownEvent;
        target.RaiseEvent(args);
        return args.Handled;
    }

    public static void Type(UIElement target, string text) =>
        target.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,
            new TextComposition(InputManager.Current, target, text)) { RoutedEvent = UIElement.TextInputEvent });

    public static void Release(UIElement target) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = Mouse.MouseUpEvent,
        });

    public static void Click(UIElement target) => target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
