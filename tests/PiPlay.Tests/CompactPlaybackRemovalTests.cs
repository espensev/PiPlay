using System.IO;
using System.Text.RegularExpressions;

namespace PiPlay.Tests;

/// <summary>
/// Pins the Compact playback removal (ADR-0010): the dormant embedded-player mode, its local
/// shell, and its settings/profile plumbing are gone from production source. Git history keeps
/// the restore point. Source-grep shape follows PlayerShellAssetTests (pre-deletion precedent).
/// </summary>
public class CompactPlaybackRemovalTests
{
    // Compact-only identifiers. The unrelated SourceToolbarTier.Compact / theme-density
    // "compact" wording is deliberately NOT matched: only full symbols are.
    private static readonly Regex Banished = new(
        @"PlayerShell|piplay\.local|BuildShellUrl|PlaybackMode|CompactPlayerEnabled|CompactMode|ErrorBar|InboundShellMessage",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static TheoryData<string> ProductionSources()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(XamlTestFiles.SrcDir, "*.*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("player-shell", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("player.html", StringComparison.OrdinalIgnoreCase)) continue;   // deleted with the mode
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) continue;
            data.Add(file);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(ProductionSources))]
    public void Production_source_carries_no_compact_playback_symbols(string file)
    {
        var text = File.ReadAllText(file);
        Assert.False(Banished.IsMatch(text), $"{Path.GetFileName(file)} still references removed Compact playback symbols.");
    }
}
