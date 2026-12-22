using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace PiPlay.Tests;

/// <summary>
/// A real window that has the keyboard, and keys as Windows delivers them: messages through WPF's whole
/// input system. So Tab, Enter, Escape, the default button and the focus behave as in the app, which an
/// event raised on an element does not show. The window is active inside this thread only, and Windows
/// keeps it off the screen.
/// </summary>
internal static class LiveWindow
{
    private const uint KeyDownMessage = 0x100, KeyUpMessage = 0x101;
    private const int DwmCloak = 13;

    [DllImport("user32")] private static extern IntPtr SetActiveWindow(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetFocus();
    [DllImport("user32")] private static extern bool ReleaseCapture();
    [DllImport("user32")] private static extern bool PostMessageW(IntPtr window, uint message, IntPtr key, IntPtr flags);
    [DllImport("user32")] private static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport("user32")] private static extern bool SetKeyboardState(byte[] keys);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Shows a window and gives it the keyboard, which lands where the app would put it.</summary>
    public static T Show<T>(T window) where T : Window
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var on = 1;
        _ = DwmSetWindowAttribute(handle, DwmCloak, ref on, sizeof(int));
        window.Show();
        Activate(window);
        return window;
    }

    /// <summary>Inside this thread only, so a run never takes the keyboard from anybody.</summary>
    public static void Activate(Window window)
    {
        SetActiveWindow(new WindowInteropHelper(window).Handle);
        Settle();
    }

    /// <summary>Lets everything that is waiting happen: messages, focus moves, layout.</summary>
    public static void Settle() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);

    public static void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        Down(key, modifiers);
        Up(key, modifiers);
    }

    /// <param name="modifiers">WPF asks Windows for these, so they are set for this thread.</param>
    public static void Down(Key key, ModifierKeys modifiers = ModifierKeys.None) => Send(key, KeyDownMessage, 0, modifiers);

    public static void Up(Key key, ModifierKeys modifiers = ModifierKeys.None) => Send(key, KeyUpMessage, 0xC0000000, modifiers);

    /// <summary>Something else takes the mouse, as another window can at any time.</summary>
    public static void TakeTheMouse()
    {
        ReleaseCapture();
        Settle();
    }

    private static void Send(Key key, uint message, uint flags, ModifierKeys modifiers)
    {
        var held = new byte[256];
        if (modifiers.HasFlag(ModifierKeys.Shift)) held[0x10] = held[0xA0] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Control)) held[0x11] = held[0xA2] = 0x80;
        SetKeyboardState(held);
        var code = (uint)KeyInterop.VirtualKeyFromKey(key);
        var extended = key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End ? 1u << 24 : 0;
        PostMessageW(GetFocus(), message, (IntPtr)code,
            unchecked((IntPtr)(int)(1u | MapVirtualKeyW(code, 0) << 16 | extended | flags)));
        Settle();
        SetKeyboardState(new byte[256]);
    }
}
