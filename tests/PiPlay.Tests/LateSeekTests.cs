using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>A returned video whose page could not take the position yet: an ad was showing, or nothing was loaded.</summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class LateSeekTests
{
    private const string A = "AAAAAAAAAAA";
    private const string B = "BBBBBBBBBBB";

    /// <summary>A Source page. What it could take is what YouTube's player allows at that moment.</summary>
    private sealed class Page
    {
        public string? Address = $"https://www.youtube.com/watch?v={A}";
        public string? InPlayer = A;
        public int? At = 0;
        public bool Readable = true;
        public bool TakesTime = true;
        public string? Throws;
        public bool TimePicked, SpeedPicked, NewDocument;
        public long Now;
        public LateSeek Late;
        public List<(int? Seconds, double? Rate)> Asked { get; } = [];

        public Page() => Late = new(A, seconds: 200, playbackRate: 1.5) { Clock = () => Now };

        public PlayerState? State => !Readable ? null : new(At, Paused: false, Duration: 635, Volume: 1, Muted: false, PlaybackRate: 1)
        {
            DocumentUrl = Address,
            VideoId = InPlayer,
            TimePicked = TimePicked,
            SpeedPicked = SpeedPicked,
            NewDocument = NewDocument,
        };

        /// <summary>PiPlay looks four times a second.</summary>
        public Task<bool> Look(int afterMs = 250)
        {
            Now += afterMs;
            return Late.TryFinishAsync(Address, () => Task.FromResult(State), Retime);
        }

        private Task<RetimeResult> Retime(PlayerState seen, int? seconds, double? rate)
        {
            Assert.Equal(State, seen);
            Asked.Add((seconds, rate));
            if (!TakesTime) return Task.FromResult(new RetimeResult("an ad is showing", null, null, null, null, null));
            if (Throws is null) At = seconds ?? At;
            return Task.FromResult(new RetimeResult(null, Throws, seconds, At, rate, rate));
        }

        /// <summary>Until it is done: the look after a write makes sure that it stayed.</summary>
        public async Task Finish()
        {
            for (var looks = 0; looks < 3; looks++, NewDocument = false) if (await Look()) return;
            Assert.Fail("It still waits.");
        }
    }

    [Fact]
    public async Task It_waits_until_the_page_takes_the_position_and_is_done_then()
    {
        var page = new Page { TakesTime = false };   // the page's own guard: an ad is showing
        Assert.False(await page.Look());
        Assert.False(await page.Look());

        page.TakesTime = true;
        await page.Finish();

        Assert.Equal((200, 1.5), page.Asked[^1]);
    }

    [Theory]
    [InlineData($"https://www.youtube.com/watch?v={B}")]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/@review")]
    [InlineData(null)]
    public async Task It_gives_up_when_the_page_has_moved_on(string? address)
    {
        var page = new Page { Address = address };

        Assert.True(await page.Look());

        Assert.Empty(page.Asked);
    }

    [Fact]
    public async Task It_leaves_the_video_before_alone()
    {
        // Back on A by address, while the player still goes on with B.
        var page = new Page { InPlayer = B, At = 400 };
        Assert.False(await page.Look());
        Assert.Empty(page.Asked);

        (page.InPlayer, page.At) = (A, 0);
        await page.Finish();
        Assert.Equal((200, 1.5), Assert.Single(page.Asked));   // where B stood says nothing about A
    }

    [Fact]
    public async Task It_waits_while_the_page_is_loading()
    {
        var page = new Page { Readable = false };

        Assert.False(await page.Look());

        Assert.Empty(page.Asked);
    }

    [Theory]
    [InlineData(198, null)]
    [InlineData(202, null)]
    [InlineData(197, 200)]
    [InlineData(203, 200)]
    [InlineData(null, 200)]
    public async Task A_video_that_is_already_there_does_not_jump(int? at, int? seeksTo)
    {
        var page = new Page { At = at };

        await page.Finish();

        Assert.Equal((seeksTo, 1.5), Assert.Single(page.Asked));
    }

    [Theory]
    [InlineData(900)]
    [InlineData(3)]
    public async Task A_time_that_someone_picks_meanwhile_counts(int picked)
    {
        // Someone clicks a time in a comment or a chapter while the ad still runs.
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        page.At = picked;
        Assert.False(await page.Look());
        page.TakesTime = true;
        await page.Finish();

        Assert.Equal((null, 1.5), page.Asked[^1]);   // the speed still belongs to the video
    }

    [Fact]
    public async Task A_time_picked_just_as_the_ad_ends_counts()
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.TakesTime) = (900, true);
        Assert.True(await page.Look());

        Assert.Equal((null, 1.5), page.Asked[^1]);
    }

    [Theory]
    [InlineData(250, 62)]
    [InlineData(4000, 70)]   // the page was busy, and the video played on at twice the speed
    public async Task Playing_on_is_no_choice(int afterMs, int at)
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.TakesTime) = (at, true);
        Assert.False(await page.Look(afterMs));

        Assert.Equal((200, 1.5), page.Asked[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_page_without_a_place_in_between_is_no_choice(bool hasPlayer)
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        (page.Readable, page.At) = (hasPlayer, null);   // no player yet, or one that has loaded nothing
        Assert.False(await page.Look());
        (page.Readable, page.At, page.TakesTime) = (true, 0, true);
        await page.Finish();

        Assert.Equal((200, 1.5), page.Asked[^1]);
    }

    [Theory]
    [InlineData("", "&t=900s", null)]   // a chapter opened as a new window, which PiPlay shows in this one
    [InlineData("&t=60s", "", null)]
    [InlineData("&t=60s", "&t=60s&pp=ygUEdGVzdA", 200)]
    public async Task A_page_that_loads_anew_counts_if_its_address_names_another_start(string before, string after, int? seeksTo)
    {
        var watch = $"https://www.youtube.com/watch?v={A}";
        var page = new Page { Address = watch + before, At = 60, TakesTime = false };
        Assert.False(await page.Look());

        (page.Address, page.Readable) = (watch + after, false);
        Assert.False(await page.Look());
        (page.Readable, page.At, page.TakesTime) = (true, 900, true);
        await page.Finish();

        Assert.Equal((seeksTo, 1.5), page.Asked[^1]);
    }

    [Fact]
    public async Task It_does_not_wait_for_ever()
    {
        var page = new Page { TakesTime = false };
        Assert.False(await page.Look());
        Assert.False(await page.Look(afterMs: (int)LateSeek.Patience.TotalMilliseconds - 1));
        Assert.Null(page.Late.Missed);

        page.TakesTime = true;
        Assert.True(await page.Look(afterMs: 1));

        Assert.Equal(2, page.Asked.Count);
        Assert.Equal((200, 1.5), page.Late.Missed);
    }

    [Fact]
    public async Task A_write_that_fails_three_times_is_given_up()
    {
        var page = new Page { Throws = "TypeError" };
        Assert.False(await page.Look());
        Assert.False(await page.Look());
        Assert.True(await page.Look());

        Assert.Equal((200, 1.5), page.Late.Missed);
    }

    [Theory]
    [InlineData(true, 200)]
    [InlineData(false, null)]
    public async Task A_reload_is_no_choice_even_if_PiPlay_never_saw_the_page_empty(bool newDocument, int? seeksTo)
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.NewDocument, page.TakesTime) = (0, newDocument, true);
        await page.Finish();

        Assert.Equal((seeksTo, 1.5), page.Asked[^1]);
    }

    [Fact]
    public async Task What_someone_picks_replaces_what_waits()
    {
        var page = new Page { TakesTime = false };
        Assert.False(await page.Look());

        page.SpeedPicked = true;
        Assert.False(await page.Look());
        Assert.Equal((200, null), page.Asked[^1]);

        page.TimePicked = true;
        Assert.True(await page.Look());   // nothing is left
        Assert.Equal(2, page.Asked.Count);
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task A_time_picked_right_after_the_write_counts()
    {
        var page = new Page();
        Assert.False(await page.Look());

        (page.At, page.TimePicked) = (30, true);
        Assert.True(await page.Look());

        Assert.Single(page.Asked);
    }

    [Fact]
    public void A_new_Popout_takes_over_the_position_that_was_still_waiting()
    {
        var page = new Page { At = 0 };

        var state = page.Late.Correct(page.State)!;

        Assert.Equal((200, 1.5), (state.CurrentTime, state.PlaybackRate));
        Assert.Equal((page.State!.Volume, page.State.DocumentUrl, page.State.VideoId), (state.Volume, state.DocumentUrl, state.VideoId));
        var nothing = new LateSeek(A, null, null).Correct(page.State)!;
        Assert.Equal((0, 1), (nothing.CurrentTime, nothing.PlaybackRate));
    }

    [Fact]
    public async Task A_new_Popout_starts_at_the_time_that_someone_picked_meanwhile()
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        page.At = 900;   // and Pop out video at once, before PiPlay's next look
        var state = page.Late.Correct(page.State)!;

        Assert.Equal((900, 1.5), (state.CurrentTime, state.PlaybackRate));
    }

    [Fact]
    public void A_new_Popout_of_another_video_does_not()
    {
        var page = new Page { Address = $"https://www.youtube.com/watch?v={B}", InPlayer = B, At = 7 };

        Assert.Equal(page.State, page.Late.Correct(page.State));
        Assert.Null(page.Late.Correct(null));
    }
}
