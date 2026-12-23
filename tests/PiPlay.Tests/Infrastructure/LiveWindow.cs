using System.Runtime.ExceptionServices;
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
        Cloak(new WindowInteropHelper(window).EnsureHandle());
        window.Show();
        Activate(window);
        return window;
    }

    /// <summary>A popup gets a window of its own each time it opens. This keeps it off the screen too.</summary>
    public static void CloakPopup(UIElement content) => PresentationSource.AddSourceChangedHandler(content, (_, e) =>
    {
        if (e.NewSource is HwndSource popup) Cloak(popup.Handle);
    });

    private static void Cloak(IntPtr handle)
    {
        var on = 1;
        _ = DwmSetWindowAttribute(handle, DwmCloak, ref on, sizeof(int));
    }

    /// <summary>
    /// Opens a dialog the way the app does, which waits until the dialog has closed, and drives it meanwhile.
    /// Where another one opens, out of the first or after it, the next in line drives that.
    /// </summary>
    public static void During(Action open, params Action<Window>[] drive)
    {
        var known = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToHashSet();
        var timers = new List<DispatcherTimer>();
        var driven = 0;
        Exception? failure = null;

        void LookOut()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
            timer.Tick += (_, _) =>
            {
                var dialog = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.IsVisible && !known.Contains(w));
                if (dialog is null) return;
                timer.Stop();
                known.Add(dialog);
                LookOut();
                try
                {
                    var turn = driven++;
                    Assert.True(turn < drive.Length, $"Nobody expected '{dialog.Title}'.");
                    Activate(dialog);
                    drive[turn](dialog);
                    Settle();
                }
                catch (Exception e)
                {
                    failure ??= e;   // thrown here it would end the test run
                }
                if (dialog.IsVisible) dialog.Close();
            };
            timers.Add(timer);
            timer.Start();
        }

        // The app shows its dialogs itself, so a style cloaks them: it applies before a window has its handle.
        var resources = Application.Current.Resources;
        Type[] hidden = [typeof(Window), typeof(SettingsWindow)];
        foreach (var type in hidden)
            resources[type] = new Style(type)
            {
                Setters = { new Setter(CloakedProperty, true), new Setter(Window.ShowActivatedProperty, false) },
            };
        LookOut();
        try
        {
            open();
            Settle();
        }
        finally
        {
            timers.ForEach(t => t.Stop());
            foreach (var type in hidden) resources.Remove(type);
        }
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
        Assert.Equal(drive.Length, driven);
    }

    private static readonly DependencyProperty CloakedProperty = DependencyProperty.RegisterAttached(
        "Cloaked", typeof(bool), typeof(LiveWindow), new PropertyMetadata(false, (window, _) =>
            ((Window)window).SourceInitialized += (sender, _) => Cloak(new WindowInteropHelper((Window)sender!).Handle)));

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

    /// <summary>What Windows sends while a key stays down: the same press, marked as one that was down before.</summary>
    public static void Hold(Key key, int repeats = 3)
    {
        for (var i = 0; i < repeats; i++) Send(key, KeyDownMessage, 0x40000000, ModifierKeys.None);
    }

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
