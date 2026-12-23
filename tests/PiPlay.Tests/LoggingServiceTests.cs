using System.IO;
using System.Text;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// Locks the URL-redaction contract (spec §18): logs must never carry the query string, which
/// can hold tokens, timestamps, or playlist context. Surfaced by the spec-conformance review
/// as untested security-relevant logic.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class LoggingServiceTests
{
    [Theory]
    [InlineData(null, "(none)")]
    [InlineData("", "(none)")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=30s", "https://www.youtube.com/watch")]
    [InlineData("https://accounts.google.com/signin?token=SUPERSECRET", "https://accounts.google.com/signin")]
    [InlineData("not a url?token=SUPERSECRET", "not a url?<redacted>")]
    public void RedactUrl_redacts_query_strings_and_handles_empty(string? input, string expected)
    {
        Assert.Equal(expected, Log.RedactUrl(input));
    }
}

/// <summary>
/// The delivery contract, now that callers hand entries to a background writer instead of appending
/// synchronously on the UI thread (a burst of DOM failures used to mean a disk write per poll tick).
/// Async delivery is only acceptable if nothing is lost: entries must still land, an exit must drain
/// what is still queued, and rotation must work off the in-memory byte count - there is no longer a
/// stat per entry to notice an oversized file for us.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class LoggingServiceDeliveryTests : IDisposable
{
    private readonly string? _previousRoot = Environment.GetEnvironmentVariable("PIPLAY_DATA_ROOT");
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "PiPlayLogTests-" + Guid.NewGuid().ToString("N"));

    private string LogFile => Path.Combine(_root, "logs", "piplay.log");

    /// <summary>Point the logger at a private data root and start its writer there.</summary>
    private void InitInTempRoot()
    {
        Environment.SetEnvironmentVariable("PIPLAY_DATA_ROOT", _root);
        Log.Init();
    }

    public void Dispose()
    {
        Log.Shutdown();
        Environment.SetEnvironmentVariable("PIPLAY_DATA_ROOT", _previousRoot);
        Log.Init();   // hand the rest of the (serial) suite a working logger on the shared temp root
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Queued_entries_reach_the_file()
    {
        InitInTempRoot();

        Log.Info("hello from the queue");
        Log.Warn("a warning");
        Log.Error("a failure");
        Log.Error("while doing the thing", new InvalidOperationException("boom"));
        Assert.True(Log.FlushForTests(TimeSpan.FromSeconds(10)), "the writer did not drain in time");

        var text = File.ReadAllText(LogFile);
        Assert.Contains("[INFO] hello from the queue", text);
        Assert.Contains("[WARN] a warning", text);
        Assert.Contains("[ERROR] a failure", text);
        Assert.Contains("[ERROR] while doing the thing :: InvalidOperationException: boom", text);
    }

    [Fact]
    public async Task LateSeek_logs_one_warning_even_if_the_page_keeps_loading_after_timeout()
    {
        InitInTempRoot();
        long now = 0;
        var late = new LateSeek("AAAAAAAAAAA", 200, 1.5) { Clock = () => now };
        Task<bool> Look() => late.TryFinishAsync("https://www.youtube.com/watch?v=AAAAAAAAAAA",
            () => Task.FromResult<PlayerState?>(null),
            (_, _, _, _) => throw new InvalidOperationException("No video to retime."),
            (_, _, _) => throw new InvalidOperationException("No video to unmute."));

        Assert.False(await Look());
        now = (long)LateSeek.Patience.TotalMilliseconds;
        Assert.True(await Look());
        // MainWindow keeps polling until the pending return has finished loading.
        now += 250;
        Assert.True(await Look());

        Assert.True(Log.FlushForTests(TimeSpan.FromSeconds(10)));
        Assert.Single(File.ReadLines(LogFile), line => line.Contains("[WARN] Returned video:"));
    }

    [Fact]
    public void Shutdown_drains_entries_still_in_flight()
    {
        // The reason App.OnExit calls Log.Shutdown: entries logged just before exit must not be lost
        // merely because the write is no longer synchronous.
        InitInTempRoot();

        for (var i = 0; i < 200; i++) Log.Info($"entry {i}");
        Log.Shutdown();   // no explicit flush - Shutdown itself has to drain

        var lines = File.ReadAllLines(LogFile);
        Assert.Equal(200, lines.Count(l => l.Contains("[INFO] entry ")));
        Assert.Contains(lines, l => l.Contains("[INFO] entry 199"));
    }

    [Fact]
    public void Rotation_seeds_its_byte_count_from_the_file_on_disk()
    {
        // Init reads the existing length once. Without that seed an already-oversized log would never
        // roll, because nothing stats the file per entry any more.
        Directory.CreateDirectory(Path.Combine(_root, "logs"));
        File.WriteAllText(LogFile, new string('x', 1_000_001), Encoding.UTF8);

        InitInTempRoot();
        Log.Info("first entry after the oversized file");
        Assert.True(Log.FlushForTests(TimeSpan.FromSeconds(10)));

        Assert.True(File.Exists(LogFile + ".1"), "the oversized log was not rotated out");
        Assert.True(new FileInfo(LogFile + ".1").Length > 1_000_000, "the rotated file is not the oversized one");

        var text = File.ReadAllText(LogFile);
        Assert.Contains("first entry after the oversized file", text);
        Assert.DoesNotContain("xxxx", text);   // the live file is the fresh one
    }

    [Fact]
    public void Rotation_tracks_bytes_written_since_init()
    {
        InitInTempRoot();

        // Cross the 1 MB cap purely through logged volume: the in-memory counter is the only thing
        // that can notice, since the writer never stats the file.
        var chunk = new string('y', 10_000);
        for (var i = 0; i < 120; i++) Log.Info(chunk);
        Assert.True(Log.FlushForTests(TimeSpan.FromSeconds(30)));

        Assert.True(File.Exists(LogFile + ".1"), "1.2 MB of entries did not trigger a rotation");
        Assert.True(new FileInfo(LogFile).Length < 1_000_000, "the live log kept growing past the cap");
    }

    [Fact]
    public void Queue_overflow_drops_entries_instead_of_blocking_the_caller()
    {
        // This is the invariant the whole change exists for. If a full queue ever BLOCKS the caller,
        // the UI thread stalls on the disk - strictly worse than the synchronous append this replaced.
        // Park the writer so the bounded queue genuinely fills, then prove the caller sailed through.
        var gate = new ManualResetEventSlim(false);
        try
        {
            InitInTempRoot();
            Log.ParkWriterForTests(gate);   // the writer parks on this queued entry, not a static gate

            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 6000; i++) Log.Info($"burst {i}");   // > MaxQueuedEntries (4096)
            sw.Stop();

            Assert.True(Log.DroppedCountForTests > 0,
                "a 6000-entry burst against a parked writer dropped nothing - the queue is not bounded");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5),
                $"enqueueing blocked the caller for {sw.Elapsed} - a full queue must drop, not block");

            gate.Set();       // release the writer
            Log.Shutdown();   // drain + join

            // The loss is reported rather than silent: a gap you cannot see is worse than a slow log.
            Assert.Contains("Log queue overflowed; dropped", File.ReadAllText(LogFile));
        }
        finally
        {
            gate.Set();
            gate.Dispose();
        }
    }

    [Fact]
    public void Logging_after_shutdown_is_a_silent_no_op()
    {
        InitInTempRoot();
        Log.Info("before");
        Log.Shutdown();

        // Q-6: logging must never throw, including on the far side of shutdown.
        var ex = Record.Exception(() =>
        {
            Log.Info("after");
            Log.Warn("after");
            Log.Error("after", new InvalidOperationException("boom"));
            Log.Shutdown();   // double shutdown
        });

        Assert.Null(ex);
        var text = File.ReadAllText(LogFile);
        Assert.Contains("before", text);
        Assert.DoesNotContain("[INFO] after", text);
    }

    [Fact]
    public void Failed_init_disables_logging_instead_of_throwing()
    {
        // An unusable data root must degrade to "no logging", never take the app down at startup.
        Environment.SetEnvironmentVariable("PIPLAY_DATA_ROOT", "\0:\\not-a-path");

        var ex = Record.Exception(() =>
        {
            Log.Init();
            Log.Info("swallowed");
        });

        Assert.Null(ex);
    }
}
