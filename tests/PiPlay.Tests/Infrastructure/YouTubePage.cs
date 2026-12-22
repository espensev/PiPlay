using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace PiPlay.Tests;

/// <summary>
/// A YouTube page that runs PiPlay's own scripts, in Node (YouTubePageHost.cjs). With a
/// <see cref="StandInPage"/> in front of it, a test follows a video through the whole app and then asks
/// where it stands, instead of comparing the text of scripts.
/// </summary>
internal sealed class YouTubePage
{
    private static readonly Lazy<Process> Node = new(Start);
    private static int _pages;
    private readonly int _id = Interlocked.Increment(ref _pages);

    public YouTubePage(string address, string video, int at) => Ask(new { page = _id, open = new { address, video, at } });

    /// <summary>What WebView2 hands over for a script.</summary>
    public string Run(string script) => Ask(new { page = _id, run = script });

    /// <summary>Lets the test act as YouTube or as a person; <c>page</c> is the page.</summary>
    public string Does(string expression) => Ask(new { page = _id, does = expression });

    public string Address => JsonSerializer.Deserialize<string>(Does("page.address"))!;
    public double At => double.Parse(Does("page.media.currentTime"), System.Globalization.CultureInfo.InvariantCulture);
    public double Speed => double.Parse(Does("page.media.playbackRate"), System.Globalization.CultureInfo.InvariantCulture);
    public bool Paused => Does("page.media.paused") == "true";
    public string[] Writes => JsonSerializer.Deserialize<string[]>(Does("page.writes"))!;

    private static string Ask(object request)
    {
        lock (Node)
        {
            Node.Value.StandardInput.WriteLine(JsonSerializer.Serialize(request));
            using var reply = JsonDocument.Parse(Node.Value.StandardOutput.ReadLine()
                ?? throw new InvalidOperationException("The Node page has ended."));
            return reply.RootElement.TryGetProperty("error", out var error)
                ? throw new InvalidOperationException(error.GetString())
                : reply.RootElement.GetProperty("value").GetString()!;
        }
    }

    private static Process Start()
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
        };
        start.ArgumentList.Add(Path.GetFullPath(Path.Combine(
            XamlTestFiles.SrcDir, "..", "..", "tests", "PiPlay.Tests", "Infrastructure", "YouTubePageHost.cjs")));
        return Process.Start(start)!;   // it ends with the tests, when its input closes
    }
}
