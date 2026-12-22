using System.Diagnostics;

namespace PiPlay.Services;

/// <summary>Opens http(s) links in the user's default browser; anything else is ignored.</summary>
internal static class ExternalLinks
{
    // Tests see the link; the app starts the browser.
    internal static Action<string> Start { get; set; } = url =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public static void Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
        try { Start(url); }
        catch (Exception ex) { Log.Error("Failed to open an external link.", ex); }
    }
}
