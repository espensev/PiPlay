using Microsoft.Web.WebView2.Core;

namespace PiPlay.Services;

/// <summary>
/// Pure decision logic for <see cref="CoreWebView2.ProcessFailed"/> (spec 15.4): which process
/// failures mean the page is gone and need PiPlay's recovery panel, and which WebView2 recovers
/// by itself so they must only be logged. Kept free of WPF types so every enum kind is pinned
/// by tests; a WebView2 SDK update that adds a kind fails those tests until it is classified.
/// </summary>
public static class BrowserFailurePolicy
{
    /// <summary>
    /// Whether the failure destroys the visible page: only the browser process (which kills the
    /// environment and every CoreWebView2 in it) and the render process (whose document is gone)
    /// do. Renderer-unresponsive, GPU, utility, sandbox-helper, PPAPI, sub-frame-render and
    /// unknown kinds are recovered or non-fatal in WebView2 itself.
    /// </summary>
    public static bool IsPageGone(CoreWebView2ProcessFailedKind kind) => kind is
        CoreWebView2ProcessFailedKind.BrowserProcessExited or
        CoreWebView2ProcessFailedKind.RenderProcessExited;

    /// <summary>
    /// Whether the failure kills the shared environment and every CoreWebView2, so recovery must
    /// recreate them (WebView2 documented behavior on browser-process exit). A render-process
    /// exit leaves the core alive; retry only needs to navigate.
    /// </summary>
    public static bool RequiresBrowserRebuild(CoreWebView2ProcessFailedKind kind) =>
        kind == CoreWebView2ProcessFailedKind.BrowserProcessExited;

    /// <summary>
    /// What a browser that did not start means for the user, and what to do. The causes are the ones that
    /// CreateCoreWebView2EnvironmentWithOptions documents; the exception itself goes to the log.
    /// </summary>
    internal static string ExplainStart(Exception error, string dataFolder) => "PiPlay couldn't start its browser.\n\n" +
        (uint)error.HResult switch
        {
            0x80070005 => $"PiPlay may not write to the browser's folder, {dataFolder}. Check its permissions, then click Retry.",
            0x8007139F => "Another program uses the browser's data, perhaps a PiPlay that has not closed yet. " +
                          "Close it, then click Retry.",
            0x80070070 => $"The drive is full. Free some space on the drive of {dataFolder}, then click Retry.",
            _ => "Click Retry. If that does not help, restart the computer.",
        };
}
