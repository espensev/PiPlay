using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// What PiPlay does to the page in the main window while a video goes to the Popout and comes back
/// (spec 13 and 14). The page is a stand-in, the main window is out of sight, and the Popout never shows.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SourcePlaybackTests : IDisposable
{
    private const string A = "AAAAAAAAAAA";
    private const string B = "BBBBBBBBBBB";

    /// <summary>The main window with a video in it, playing.</summary>
    private sealed class Source
    {
        private readonly StandInPage _page = new();

        public Source(string? address = null)
        {
            // A video that comes back shows a hidden main window, and that one starts its browser first.
            (Window.Left, Window.Top) = (-30000, -30000);
            Window.Show();
            Window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

            App.SharedWebViewEnvironment.EnvironmentForTests =
                (CoreWebView2Environment)RuntimeHelpers.GetUninitializedObject(typeof(CoreWebView2Environment));
            _page.OpenIn(Window.Browser);
            _page.Answer = Answer;
            Window.SetBrowserReadyForTests(true);
            Window.ShowPopout = popout => Popout = popout;
            Window.SayNotPoppedOut = (_, why) => Said.Add(why);
            Address = address ?? Watch(A);
        }

        public MainWindow Window { get; } = new(new AppSettings())
        {
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };

        public PlayerWindow? Popout { get; private set; }
        public List<string> Said { get; } = [];

        public string Address
        {
            get => _page.Address;
            set => Window.SourceAddressChangedForTests(_page.Address = value);
        }

        public string InPlayer { get; set; } = A;
        public int At { get; set; } = 60;
        public bool Paused { get; set; }
        public bool AdShows { get; set; }
        public bool Muted => _page.Muted;

        /// <summary>The script that the page is slow to answer. PiPlay runs one at a time.</summary>
        public string? SlowWith { get; set; }
        public void AnswerNow() => _page.AnswerNow();

        /// <summary>What PiPlay ran in the page, and whether the page was silent by then.</summary>
        public List<(string Script, bool Silent)> Ran { get; } = [];

        private string? Answer(string script)
        {
            if (script == SlowWith) return null;
            if (script == YouTubeDomBridge.ReadStateScript)
            {
                return JsonSerializer.Serialize(new
                {
                    documentUrl = Address, videoId = InPlayer, currentTime = At, paused = Paused, hasPlayed = true,
                    duration = 635, volume = 0.4, muted = false, playbackRate = AdShows ? (double?)null : 1,
                });
            }

            Ran.Add((script, _page.Muted));
            return script == YouTubeDomBridge.SuppressPlaybackScript ? "true"
                : !script.Contains("return mayRetime;") ? "null"
                : AdShows ? "false" : "true";
        }

        public void PopOut()
        {
            Popout = null;
            Assert.True(Window.StartVideoPopoutForTests().IsCompletedSuccessfully);
            Assert.NotNull(Popout);
        }

        public void FailToPopOut()
        {
            Window.ShowPopout = _ => throw new InvalidOperationException("No Popout.");
            Assert.True(Window.StartVideoPopoutForTests().IsCompletedSuccessfully);
            Assert.Single(Said);
            Assert.False(Window.HasPlayerForTests);
        }

        /// <summary>The Popout has played on, and closes.</summary>
        public void BringBack(int at, double rate = 1.5)
        {
            Popout!.ApplyReturnPlaybackState(new PlayerState(at, Paused: false, 635, 0.4, Muted: false, rate)
            {
                DocumentUrl = Watch(A),
                VideoId = A,
                HasPlayed = true,
            }, Watch(A));
            Ran.Clear();
            Popout.Close();
            Assert.False(Window.HasPlayerForTests);
        }

        /// <summary>A video that came back at 200 seconds and 1.5 times the speed, into an ad.</summary>
        public static Source WithAPositionThatWaits(string start = "")
        {
            var source = new Source(Watch(A) + start);
            source.PopOut();
            source.AdShows = true;
            source.BringBack(at: 200);
            Assert.Contains(source.Ran, r => r.Script == YouTubeDomBridge.BuildSeekAndPlayScript(200));
            source.Ran.Clear();
            return source;
        }
    }

    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    private static readonly (string Script, bool Silent) SetsThePosition = (YouTubeDomBridge.BuildRetimeScript(200, 1.5), false);

    [Fact]
    public void The_Source_is_silent_from_before_the_pop_out_until_the_Popout_closes() => StaTestThread.Invoke(() =>
    {
        var source = new Source();

        source.PopOut();

        Assert.Equal($"{Watch(A)}&t=60s", source.Popout!.CurrentUrlForTests);
        Assert.Equal((YouTubeDomBridge.SuppressPlaybackScript, true), source.Ran[^1]);
        Assert.True(source.Muted);

        source.BringBack(at: 200);

        Assert.False(source.Muted);
        Assert.Equal((YouTubeDomBridge.BuildSeekAndPlayScript(200), false), source.Ran[^1]);
    });

    [Fact]
    public void A_Popout_that_does_not_open_gives_the_video_back() => StaTestThread.Invoke(() =>
    {
        var source = new Source();

        source.FailToPopOut();

        Assert.False(source.Muted);
        Assert.Contains("v.play()", source.Ran[^1].Script);
    });

    [Fact]
    public void A_video_that_was_just_picked_plays_although_the_one_before_is_paused() => StaTestThread.Invoke(() =>
    {
        var source = new Source { InPlayer = B, Paused = true };   // the player has not followed yet

        source.PopOut();

        Assert.Equal(Watch(A), source.Popout!.CurrentUrlForTests);   // and not at the time of B
        Assert.True(source.Popout.TakePlayNudge(
            new PlayerState(0, Paused: true, 635, 1, false, 1) { DocumentUrl = Watch(A), VideoId = A }));
    });

    [Fact]
    public void Where_the_address_names_no_video_the_player_does() => StaTestThread.Invoke(() =>
    {
        var source = new Source("https://music.youtube.com/explore") { InPlayer = B };

        source.PopOut();

        Assert.Equal($"{Watch(B)}&t=60s", source.Popout!.CurrentUrlForTests);
    });

    [Theory]
    [InlineData(9, "")]
    [InlineData(11, "&t=60s")]
    public void A_player_that_keeps_to_another_name_for_ten_seconds_plays_that_video(int seconds, string start) =>
        StaTestThread.Invoke(() =>
        {
            var source = new Source($"https://music.youtube.com/watch?v={A}") { InPlayer = B };
            source.Window.SourceAddressSinceForTests -= seconds * 1000;

            source.PopOut();

            Assert.Equal(Watch(A) + start, source.Popout!.CurrentUrlForTests);
        });

    [Fact]
    public void A_position_waits_for_the_end_of_an_ad_and_is_set_once() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        StaTestThread.PumpFor(400);
        Assert.All(source.Ran, r => Assert.Equal(SetsThePosition, r));   // the page itself refuses it

        source.Ran.Clear();
        source.AdShows = false;
        StaTestThread.PumpFor(800);

        Assert.Equal(SetsThePosition, Assert.Single(source.Ran));
    });

    [Fact]
    public void A_new_Popout_takes_the_waiting_position_over() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.PopOut();

        Assert.Equal($"{Watch(A)}&t=200s", source.Popout!.CurrentUrlForTests);
        source.AdShows = false;
        StaTestThread.PumpFor(400);
        Assert.DoesNotContain(source.Ran, r => r.Script == SetsThePosition.Script && r.Silent);
    });

    [Fact]
    public void A_Popout_that_does_not_open_leaves_the_position_waiting() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.FailToPopOut();
        source.Ran.Clear();
        source.AdShows = false;
        StaTestThread.PumpFor(400);

        Assert.Equal(SetsThePosition, Assert.Single(source.Ran));
    });

    [Fact]
    public void A_look_that_ends_after_the_pop_out_sets_nothing_any_more() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();
        source.SlowWith = YouTubeDomBridge.SuppressPlaybackScript;
        var launch = source.Window.StartVideoPopoutForTests();
        StaTestThread.PumpFor(400);   // the next look queues behind the launch

        source.SlowWith = YouTubeDomBridge.ReadStateScript;
        source.AnswerNow();
        StaTestThread.PumpFor(100);
        Assert.True(launch.IsCompletedSuccessfully);
        Assert.NotNull(source.Popout);

        (source.SlowWith, source.AdShows) = (null, false);
        source.AnswerNow();
        StaTestThread.PumpFor(100);

        Assert.DoesNotContain(source.Ran, r => r.Script == SetsThePosition.Script && r.Silent);
    });

    [Theory]
    [InlineData("", "&t=0s", false)]           // the page's address then names no start either
    [InlineData("&t=900s", "&t=900s", false)]  // a profile that is opened again
    [InlineData("&t=900s", "&t=900s", true)]
    public void An_address_that_names_a_time_ends_the_wait(string page, string opened, bool asNewWindow) => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits(page);

        if (!asNewWindow) source.Window.NavigateTo(Watch(A) + opened);
        else typeof(MainWindow).GetMethod("Core_NewWindowRequested", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(source.Window, [null, StandIn.Under<CoreWebView2NewWindowRequestedEventArgs>((member, _) => member == "get_uri" ? Watch(A) + opened : null)]);
        source.AdShows = false;
        StaTestThread.PumpFor(400);

        Assert.Empty(source.Ran);
    });

    [Fact]
    public void Opening_the_same_address_again_is_a_reload_and_leaves_the_position_waiting() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.Window.NavigateTo(Watch(A));
        source.AdShows = false;
        StaTestThread.PumpFor(400);

        Assert.Equal(SetsThePosition, Assert.Single(source.Ran));
    });

    [Fact]
    public void An_address_that_opens_in_the_browser_instead_leaves_the_position_waiting() => StaTestThread.Invoke(() =>
    {
        var source = Source.WithAPositionThatWaits();

        source.Window.NavigateTo("https://example.org/");   // the page itself stays
        source.AdShows = false;
        StaTestThread.PumpFor(400);

        Assert.Equal(SetsThePosition, Assert.Single(source.Ran));
    });

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        App.SharedWebViewEnvironment.EnvironmentForTests = null;
        foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
    });
}
