using System.Diagnostics;

namespace PiPlay.Services;

/// <summary>Opens http(s) links in the user's default browser, and nothing else.</summary>
internal static class ExternalLinks
{
    // Tests see the link; the app starts the browser.
    internal static Action<string> Start { get; set; } = url =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    /// <returns>False when nothing was opened.</returns>
    public static bool Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        try
        {
            Start(url);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Failed to open an external link.", ex);
            return false;
        }
    }
}
