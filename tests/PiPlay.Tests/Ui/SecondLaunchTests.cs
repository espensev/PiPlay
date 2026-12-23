using System.Runtime.InteropServices;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// A second launch while PiPlay asks about the settings. The question is a native message box, and PiPlay has no
/// window of its own yet. The box may stand behind another program, and Windows can have put a helper window
/// into the process, always on top, which .NET then takes for the main window (seen live, #92).
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SecondLaunchTests
{
    [Fact]
    public void The_question_comes_above_the_others_and_not_the_helper_of_Windows() => StaTestThread.Invoke(() =>
    {
        Assert.Equal(IntPtr.Zero, WindowPlacementService.FindMessageBox());
        var box = Open("#32770", topmost: false);
        var other = Open("STATIC", topmost: false);
        var helper = Open("STATIC", topmost: true);
        try
        {
            Assert.Contains(other, Above(box));

            Assert.Equal(box, WindowPlacementService.FindMessageBox());
            WindowPlacementService.Raise(WindowPlacementService.FindMessageBox());

            Assert.DoesNotContain(other, Above(box));
        }
        finally { foreach (var window in new[] { helper, other, box }) DestroyWindow(window); }
    });

    private static IEnumerable<IntPtr> Above(IntPtr window)
    {
        while ((window = GetWindow(window, 3)) != IntPtr.Zero) yield return window;   // GW_HWNDPREV
    }

    /// <summary>A visible window outside every display, which never takes the focus.</summary>
    private static IntPtr Open(string windowClass, bool topmost)
    {
        const uint noActivate = 0x08000000, toolWindow = 0x80, alwaysOnTop = 0x8, popup = 0x80000000, visible = 0x10000000;
        var window = CreateWindowEx(noActivate | toolWindow | (topmost ? alwaysOnTop : 0), windowClass, "PiPlay", popup | visible,
            -32000, -32000, 10, 10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, window);
        return window;
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint extendedStyle, string windowClass, string name, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
}
