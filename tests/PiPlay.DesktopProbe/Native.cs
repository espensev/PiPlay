using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int pid, tid; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public override string ToString() => $"{L},{T} {R - L}x{B - T}"; }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, IntPtr dev, IntPtr mode, int flags, uint access, IntPtr sa);
    [DllImport("user32")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string? app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32")] static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

    [DllImport("user32")] public static extern IntPtr GetCapture();
    [DllImport("user32")] public static extern IntPtr GetFocus();
    [DllImport("user32")] public static extern IntPtr GetActiveWindow();
    [DllImport("user32")] public static extern IntPtr SetActiveWindow(IntPtr h);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32")] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern uint MapVirtualKeyW(uint code, uint type);

    [DllImport("user32")] static extern IntPtr GetThreadDesktop(uint tid);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformationW(IntPtr h, int i, System.Text.StringBuilder s, int n, out int need);
    [DllImport("kernel32")] public static extern uint GetCurrentThreadId();
    public static string DesktopOf(uint tid)
    {
        var d = GetThreadDesktop(tid); if (d == IntPtr.Zero) return "(none)";
        var b = new System.Text.StringBuilder(256); return GetUserObjectInformationW(d, 2, b, 512, out _) ? b.ToString() : "(?)";
    }

    [DllImport("user32")] static extern bool GetKeyboardState(byte[] s);
    [DllImport("user32")] static extern bool SetKeyboardState(byte[] s);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder s, int n);
    [StructLayout(LayoutKind.Sequential)] struct GTI { public int cb, flags; public IntPtr active, focus, capture, menu, move, caret; public RECT r; }
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint tid, ref GTI g);
    public static void Button(bool down) { var s = new byte[256]; GetKeyboardState(s); s[1] = down ? (byte)0x80 : (byte)0; SetKeyboardState(s); }
    public static void Key(byte vk, bool down)
    {
        var s = new byte[256]; GetKeyboardState(s);
        foreach (var k in vk is 0xA2 or 0xA3 ? [vk, 0x11] : new int[] { vk }) { s[k] = down ? (byte)0x80 : (byte)0; if (down) s_held.Add(k); else s_held.Remove(k); }
        SetKeyboardState(s);
    }
    static readonly HashSet<int> s_held = [];
    /// <summary>Lets go of keys that the probe has not pressed. A thread begins with those that somebody holds on the real keyboard just then, and here they never come up.</summary>
    public static int[] LetGo()
    {
        var s = new byte[256]; GetKeyboardState(s); var stray = Enumerable.Range(8, 248).Where(k => (s[k] & 0x80) != 0 && !s_held.Contains(k)).ToArray();
        foreach (var k in stray) s[k] = 0; if (stray.Length > 0) SetKeyboardState(s); return stray;
    }
    public static string ClassOf(IntPtr h) { var b = new System.Text.StringBuilder(200); GetClassNameW(h, b, 200); return b.ToString(); }
    /// <summary>The window that has captured the mouse in the input queue of <paramref name="h"/>'s thread.</summary>
    public static IntPtr CaptureSeenBy(IntPtr h) { var g = new GTI { cb = Marshal.SizeOf<GTI>() }; return GetGUIThreadInfo(GetWindowThreadProcessId(h, out _), ref g) ? g.capture : IntPtr.Zero; }
    public static IntPtr FocusSeenBy(IntPtr h) { var g = new GTI { cb = Marshal.SizeOf<GTI>() }; return GetGUIThreadInfo(GetWindowThreadProcessId(h, out _), ref g) ? g.focus : IntPtr.Zero; }

    delegate bool EachWindow(IntPtr h, IntPtr l);
    [DllImport("user32")] static extern bool EnumThreadWindows(uint tid, EachWindow f, IntPtr l);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr h, EachWindow f, IntPtr l);
    [DllImport("user32")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, System.Text.StringBuilder l);
    public static List<IntPtr> WindowsOf(uint thread) { var all = new List<IntPtr>(); EnumThreadWindows(thread, (h, _) => { all.Add(h); return true; }, IntPtr.Zero); return all; }
    [DllImport("user32")] static extern IntPtr GetTopWindow(IntPtr h);
    /// <summary>The visible windows of this desktop, front to back.</summary>
    public static IEnumerable<IntPtr> FrontToBack() { for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, 2)) if (IsWindowVisible(h)) yield return h; }
    public static List<IntPtr> ChildrenOf(IntPtr window) { var all = new List<IntPtr>(); EnumChildWindows(window, (h, _) => { all.Add(h); return true; }, IntPtr.Zero); return all; }
    public static string TextOf(IntPtr h) { var b = new System.Text.StringBuilder(2000); SendMessageW(h, 0x0D, 2000, b); return b.ToString(); }

    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    /// <summary>A picture of a window that WPF did not draw.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? Picture(IntPtr window)
    {
        if (!GetWindowRect(window, out var r)) return null;
        var screen = GetDC(IntPtr.Zero); var dc = CreateCompatibleDC(screen); var bitmap = CreateCompatibleBitmap(screen, r.R - r.L, r.B - r.T); var old = SelectObject(dc, bitmap);
        try { return PrintWindow(window, dc, 2) ? System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty, null) : null; }
        finally { SelectObject(dc, old); DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
    }

    [DllImport("user32")] public static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32")] public static extern bool ReleaseCapture();

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string n);
    [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr m, string n);
    [DllImport("kernel32")] static extern bool VirtualProtect(IntPtr a, nint n, uint p, out uint old);
    static int s_x, s_y;
    public static void Pointer(int x, int y) { s_x = x; s_y = y; }
    [UnmanagedCallersOnly] static unsafe int FakeCursor(POINT* p) { p->X = s_x; p->Y = s_y; return 1; }
    /// <summary>In this process only: the pointer is where the probe says. WPF asks Windows for it, and a hidden desktop has none.</summary>
    public static unsafe void OwnPointer()
    {
        var at = GetProcAddress(GetModuleHandleW("user32.dll"), "GetCursorPos");
        delegate* unmanaged<POINT*, int> f = &FakeCursor;
        VirtualProtect(at, 16, 0x40, out var old);
        var b = (byte*)at; b[0] = 0x48; b[1] = 0xB8; *(long*)(b + 2) = (long)f; b[10] = 0xFF; b[11] = 0xE0;   // mov rax, f; jmp rax
        VirtualProtect(at, 16, old, out _);
    }

    /// <summary>Run this same program on a desktop of its own, which is never the one on screen.</summary>
    public static int RunOnHiddenDesktop(string exe, string args, int timeoutMs)
    {
        var name = "PiPlayCheck" + Environment.ProcessId;
        // The browser's stand-in reads the desktop's name from here (see Run-DesktopProbe.ps1).
        var kit = Environment.GetEnvironmentVariable("PROBE_KIT") ?? throw new InvalidOperationException("Start the probe with Run-DesktopProbe.ps1.");
        System.IO.File.WriteAllText(System.IO.Path.Combine(kit, "desktop.txt"), name);
        Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", System.IO.Path.Combine(kit, "rt"));
        var desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"WinSta0\" + name };
            var cmd = new System.Text.StringBuilder($"\"{exe}\" {args}");
            if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref si, out var pi)) throw new Win32Exception();
            var timedOut = WaitForSingleObject(pi.hProcess, (uint)timeoutMs) != 0;
            if (timedOut) { Console.WriteLine("TIMED OUT; stopping the probe"); TerminateProcess(pi.hProcess, 9); WaitForSingleObject(pi.hProcess, 5000); }
            GetExitCodeProcess(pi.hProcess, out var code);
            CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
            return (int)code;
        }
        finally { CloseDesktop(desktop); }
    }
}
