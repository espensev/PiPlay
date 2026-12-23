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
        public double? Speed = 1;   // null while an ad shows
        public bool Readable = true;
        public bool TakesTime = true;
        public bool HoldsTime = true, HoldsSpeed = true;   // or the write changes nothing
        public RetimeResult? Says;                         // instead of the whole answer
        public bool TimePicked, SpeedPicked, PlayPicked, NewDocument, Paused;
        public bool Started = true, Live;
        public int? KnownEnd;                              // of a stream that ran on while the page stood still
        public bool Learns = true;
        public long Now;
        public LateSeek Late;
        public List<(int? Seconds, double? Rate)> Asked { get; } = [];
        public int Reads, Pauses;
        public bool TakesSound = true;
        public List<(double?, bool?)> Sounds { get; } = [];

        public Page(int? seconds = 200, double? rate = 1.5, bool pause = false) =>
            Late = new(A, seconds, rate, pause) { Clock = () => Now };

        public PlayerState? State => !Readable ? null : new(At, Paused, Duration: 635, Volume: 1, Muted: false, Speed)
        {
            DocumentUrl = Address,
            VideoId = InPlayer,
            HasPlayed = Started,
            IsStarted = Started,
            IsLive = Live,
            TimePicked = TimePicked,
            SpeedPicked = SpeedPicked,
            PlayPicked = PlayPicked,
            NewDocument = NewDocument,
        };

        /// <summary>PiPlay looks four times a second.</summary>
        /// <param name="answerTakesMs">How long PiPlay waits for what the page told at once.</param>
        public Task<bool> Look(int afterMs = 250, int answerTakesMs = 0)
        {
            Now += afterMs;
            PlayerState? Read()
            {
                Reads++;
                var state = State;
                Now += answerTakesMs;
                return state;
            }
            return Late.TryFinishAsync(Address, () => Task.FromResult(Read()), Retime, (_, volume, muted) =>
            {
                Sounds.Add((volume, muted));
                return Task.FromResult(TakesSound);
            });
        }

        private Task<RetimeResult> Retime(PlayerState seen, int? seconds, double? rate, bool pause)
        {
            Assert.Equal(State, seen);
            if (seconds is not null || rate is not null) Asked.Add((seconds, rate));
            if (!TakesTime) return Task.FromResult(new RetimeResult("an ad is showing"));
            if (pause) Pauses++;
            Paused |= pause;
            var aim = seconds > KnownEnd ? KnownEnd : seconds;
            var answer = new RetimeResult(From: At, Aim: aim, FromRate: Speed);
            if (HoldsTime) At = aim ?? At;
            if (aim is not null && Learns) KnownEnd = null;
            if (HoldsSpeed) Speed = rate ?? Speed;
            return Task.FromResult(Says ?? answer);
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
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_paused_stream_still_needs_the_last_second_beyond_its_old_end(int ahead)
    {
        var page = new Page(1000 + ahead, rate: null, pause: true)
        {
            Live = true, At = 999, Paused = true, KnownEnd = 1000,
        };
        await page.Finish();
        Assert.Equal(1000 + ahead, page.At);
        Assert.Equal(2, page.Asked.Count);
    }

    [Theory]
    [InlineData(999, 1001, true)]
    [InlineData(1000, 1001, true)]
    [InlineData(1001, 999, true)]
    [InlineData(1001, 1000, false)]
    public async Task A_paused_return_moves_even_one_second_and_retries_a_reset(int at, int wanted, bool live)
    {
        var page = new Page(wanted, rate: null, pause: true) { Live = live, At = at, Paused = true };
        Assert.False(await page.Look());
        Assert.Equal(wanted, page.At);
        page.At = at;
        await page.Finish();
        Assert.Equal(2, page.Asked.Count);
        Assert.Equal(wanted, page.At);
        Assert.True(page.Paused);
        Assert.Null(page.Late.Missed);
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
        await page.Finish();

        Assert.Equal((null, 1.5), page.Asked[^1]);
        Assert.Equal(900, page.At);
    }

    [Theory]
    [InlineData(false, 8715)]   // an ad holds a video where it stands, so somebody moved it
    [InlineData(true, 8100)]    // a stream goes on further ahead by itself
    public async Task A_jump_at_the_end_of_an_ad_is_a_pick_only_on_a_video(bool live, int endsAt)
    {
        var page = new Page(seconds: 8100, rate: null) { Live = live, At = 8705, Speed = null, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.Speed, page.TakesTime) = (8715, 1, true);
        await page.Finish();

        Assert.Equal(endsAt, page.At);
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

    [Fact]
    public async Task Playing_on_is_no_choice_either_when_an_answer_was_late()
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look(answerTakesMs: 5000));

        (page.At, page.TakesTime) = (65, true);
        await page.Finish();

        Assert.Equal(200, page.At);
    }

    [Fact]
    public async Task A_jump_while_the_page_does_not_answer_is_a_pick()
    {
        var page = new Page { At = 60, TakesTime = false };
        Assert.False(await page.Look());

        page.Readable = false;   // it hangs, and somebody picks a line of the transcript
        Assert.False(await page.Look(afterMs: 5000));
        (page.Readable, page.At, page.TakesTime) = (true, 900, true);
        await page.Finish();

        Assert.Equal((900, 1.5), (page.At, page.Speed));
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
        (page.Readable, page.At, page.TakesTime, page.NewDocument) = (true, 0, true, !hasPlayer);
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
        (page.Readable, page.At, page.TakesTime, page.NewDocument) = (true, 900, true, true);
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

    // --- The look after a write tells what came of it. The page's own answer never does. ---

    [Theory]
    [InlineData(200, 1.5, null, null)]      // both stayed
    [InlineData(202, 1.5, null, null)]      // and it plays on
    [InlineData(60, 1.5, 200, null)]        // YouTube took the time back
    [InlineData(61, 1.0, 200, 1.5)]         // and both
    [InlineData(200, 1.0, null, 1.5)]
    [InlineData(900, 1.5, null, null)]      // somebody jumped, by a press PiPlay does not know
    [InlineData(200, 2.0, null, null)]      // or picked a speed
    [InlineData(900, 1.0, null, 1.5)]       // the one says nothing about the other
    [InlineData(60, 2.0, 200, null)]
    public async Task What_PiPlay_wrote_is_there_or_taken_back_or_replaced(int at, double speed, int? timeAgain, double? speedAgain)
    {
        var page = new Page { At = 60 };
        Assert.False(await page.Look());
        Assert.Equal((200, 1.5), Assert.Single(page.Asked));

        (page.At, page.Speed) = (at, speed);
        var done = await page.Look();

        Assert.Equal(timeAgain is null && speedAgain is null, done);
        if (done) Assert.Single(page.Asked);
        else Assert.Equal((timeAgain, speedAgain), page.Asked[^1]);
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task A_place_just_before_the_target_is_not_mistaken_for_it_playing_on()
    {
        // Three seconds later both places could have played on to 202. It is there, so nothing jumps back.
        var page = new Page(rate: null) { At = 195 };
        Assert.False(await page.Look());

        page.At = 202;
        Assert.True(await page.Look(afterMs: 3000));

        Assert.Single(page.Asked);
    }

    [Fact]
    public async Task A_stream_that_stands_at_the_place_during_an_ad_is_not_there_yet()
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 8705, Speed = null, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.Speed, page.TakesTime) = (8715, 1, true);
        await page.Finish();

        Assert.Equal(8705, page.At);
    }

    [Fact]
    public async Task A_stream_that_goes_only_as_far_as_its_page_knows_is_not_there_yet()
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 1000, KnownEnd = 1300 };
        await page.Finish();

        Assert.Equal(8705, page.At);
        Assert.Equal(2, page.Asked.Count);
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task A_stream_that_lands_at_the_start_of_its_piece_is_there()
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 8699, HoldsTime = false };
        Assert.False(await page.Look());

        page.At = 8701;   // YouTube plays a stream in pieces of five seconds
        Assert.True(await page.Look());

        Assert.Single(page.Asked);
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task A_stream_whose_page_never_learns_more_is_given_up_after_three_writes()
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 1000, KnownEnd = 1300, Learns = false };
        while (!await page.Look()) Assert.InRange(page.Reads, 1, 10);

        Assert.Equal(3, page.Asked.Count);
        Assert.Equal((8705, null), page.Late.Missed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_pick_on_the_way_to_the_place_counts(bool recognized)
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 1000, KnownEnd = 1300 };
        Assert.False(await page.Look());

        (page.At, page.TimePicked) = (400, recognized);
        await page.Finish();

        Assert.Equal(400, page.At);
    }

    [Theory]
    [InlineData(1000, 8705, 2)]   // YouTube reset the position
    [InlineData(1295, 8705, 2)]   // the first second of the piece at the old end
    [InlineData(1300, 8705, 2)]   // the old end itself
    [InlineData(1301, 1301, 1)]   // a paused stream cannot have played on
    public async Task A_paused_stream_keeps_a_pick_one_second_past_the_old_end(int at, int expected, int writes)
    {
        var page = new Page(seconds: 8705, rate: 1.5, pause: true)
            { Live = true, At = 1000, Paused = true, KnownEnd = 1300 };
        Assert.False(await page.Look());
        Assert.Equal((1300, 1.5), (page.At, page.Speed));
        page.At = at;
        await page.Finish();
        Assert.Equal((expected, 1.5), (page.At, page.Speed));
        Assert.Equal(writes, page.Asked.Count);
        Assert.True(page.Paused);
        Assert.Null(page.Late.Missed);
    }

    [Theory]
    [InlineData(1000)]   // YouTube took it back
    [InlineData(1296)]   // it reached the piece at the old end
    [InlineData(1301)]   // it played on
    public async Task A_move_explained_by_the_step_to_the_old_end_still_gets_the_position(int at)
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 1000, KnownEnd = 1300 };
        Assert.False(await page.Look());
        page.At = at;
        await page.Finish();
        Assert.Equal(8705, page.At);
        Assert.Equal(2, page.Asked.Count);
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task A_jump_while_a_live_stream_buffers_is_a_pick_and_still_gets_the_speed()
    {
        var page = new Page { Live = true, At = 60, Started = false, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.Started, page.TakesTime) = (900, true, true);
        await page.Finish();
        Assert.Equal((null, 1.5), page.Asked[^1]);
        Assert.Equal((900, 1.5), (page.At, page.Speed));
    }

    [Fact]
    public async Task Someone_who_goes_to_the_live_picture_stays_there()
    {
        // YouTube's LIVE button is a press in the player that names no time. Only the jump tells.
        var page = new Page(seconds: 8100, rate: null) { Live = true, At = 8705, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.TakesTime) = (9300, true);
        await page.Finish();

        Assert.Equal(9300, page.At);
    }

    [Fact]
    public async Task A_stream_that_cannot_be_rewound_gets_the_speed_and_misses_nothing()
    {
        var page = new Page { At = null, Live = true };
        while (!await page.Look()) Assert.InRange(page.Reads, 1, 10);

        Assert.Equal((null, 1.5), Assert.Single(page.Asked));
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task A_stream_whose_player_tells_no_place_for_a_moment_keeps_the_position()
    {
        var page = new Page(seconds: 8705, rate: null) { Live = true, At = 8800, Speed = null, TakesTime = false };
        Assert.False(await page.Look());

        for (var ads = 0; ads < 3; ads++)
        {
            (page.At, page.Speed) = (null, 1);      // the ad is over, and the player still tells of it
            Assert.False(await page.Look());
            Assert.False(await page.Look());
            (page.At, page.Speed) = (8815, null);   // and here comes the next one
            Assert.False(await page.Look());
        }
        (page.Speed, page.TakesTime) = (1, true);
        await page.Finish();

        Assert.Equal(8705, page.At);
    }

    [Theory]
    [InlineData(false, 1.0)]   // it has not started
    [InlineData(true, null)]   // an ad shows
    public async Task A_stream_that_tells_no_place_yet_keeps_the_position(bool started, double? speed)
    {
        var page = new Page(rate: null) { At = null, Live = true, Started = started, Speed = speed, TakesTime = false };
        Assert.False(await page.Look());

        (page.At, page.Started, page.Speed, page.TakesTime) = (60, true, 1, true);
        await page.Finish();

        Assert.Equal(200, page.At);
    }

    [Fact]
    public async Task What_was_written_into_a_page_that_is_gone_says_nothing_about_the_next()
    {
        var page = new Page { At = 60 };
        Assert.False(await page.Look());

        (page.NewDocument, page.At, page.Speed) = (true, 90, 1.25);   // where YouTube starts it now
        await page.Finish();

        Assert.Equal((200, 1.5), (page.At, page.Speed));
    }

    [Theory]
    [InlineData(200, 1.5)]
    [InlineData(null, 1.5)]   // the speed alone is as much a claim as the time
    [InlineData(200, null)]
    public async Task An_answer_without_content_is_no_success(int? seconds, double? rate)
    {
        var page = new Page(seconds, rate) { At = 60, Says = new RetimeResult(), HoldsTime = false, HoldsSpeed = false };
        for (var look = 0; look < 3; look++) Assert.False(await page.Look());
        Assert.True(await page.Look());

        Assert.Equal([(seconds, rate), (seconds, rate), (seconds, rate)], page.Asked);
        Assert.Equal((seconds, rate), page.Late.Missed);
    }

    [Fact]
    public async Task An_answer_without_content_does_not_hide_that_it_worked()
    {
        var page = new Page { At = 60, Says = new RetimeResult() };

        await page.Finish();

        Assert.Single(page.Asked);
        Assert.Null(page.Late.Missed);
    }

    [Fact]
    public async Task An_answer_that_never_came_is_no_failure_either()
    {
        var page = new Page { At = 60, Says = RetimeResult.NoAnswer };   // it was written all the same

        await page.Finish();

        Assert.Null(page.Late.Missed);
    }

    [Theory]
    [InlineData(false, true, 200, null)]
    [InlineData(true, false, null, 1.5)]
    public async Task Time_and_speed_are_given_up_each_on_its_own(bool holdsTime, bool holdsSpeed, int? missedTime, double? missedSpeed)
    {
        var page = new Page { At = 60, HoldsTime = holdsTime, HoldsSpeed = holdsSpeed };
        for (var look = 0; look < 3; look++) Assert.False(await page.Look());
        Assert.True(await page.Look());

        Assert.Equal((missedTime, missedSpeed), page.Late.Missed);
        Assert.Equal((holdsTime ? 200 : 60, holdsSpeed ? 1.5 : 1), (page.At, page.Speed));
        Assert.Equal(3, page.Asked.Count);
        Assert.Equal((missedTime, missedSpeed), page.Asked[^1]);   // and what had arrived was not written again
    }

    [Theory]
    [InlineData(null)]
    [InlineData(B)]
    public async Task A_player_that_does_not_name_this_video_gets_nothing(string? inPlayer)
    {
        var page = new Page { InPlayer = inPlayer, At = 60 };
        Assert.False(await page.Look());
        Assert.False(await page.Look());

        Assert.Empty(page.Asked);
        page.InPlayer = A;
        await page.Finish();
        Assert.Equal((200, 1.5), Assert.Single(page.Asked));
    }

    [Fact]
    public async Task A_speed_that_is_there_before_the_video_has_started_is_not_believed()
    {
        // YouTube sets a speed of its own as it starts a video.
        var page = new Page(seconds: null) { Started = false, Speed = 1.5 };
        Assert.False(await page.Look());

        (page.Started, page.Speed) = (true, 1);
        await page.Finish();

        Assert.Equal((null, 1.5), Assert.Single(page.Asked));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1.5)]   // YouTube's own, as it starts the video
    public async Task A_speed_that_changes_after_the_start_is_a_choice(bool started, double stands)
    {
        var page = new Page { At = 60, TakesTime = false, Started = started };
        Assert.False(await page.Look());

        (page.Speed, page.Started, page.TakesTime) = (2, true, true);
        await page.Finish();

        Assert.Equal((200, stands), (page.At, page.Speed));
    }

    [Fact]
    public async Task Once_it_has_given_up_it_asks_the_page_nothing_more()
    {
        var page = new Page { TakesTime = false };
        Assert.False(await page.Look());
        Assert.True(await page.Look(afterMs: (int)LateSeek.Patience.TotalMilliseconds));
        var reads = page.Reads;

        page.TakesTime = true;
        Assert.True(await page.Look());

        Assert.Equal(reads, page.Reads);
        Assert.Equal((200, 1.5), page.Late.Missed);
    }

    [Fact]
    public async Task The_sound_goes_with_the_wait_until_the_page_takes_it()
    {
        var page = new Page(null, null) { TakesSound = false };
        page.Late.Sound = (0.4, false);
        Assert.False(await page.Look());
        page.Readable = false;
        Assert.False(await page.Look());   // no answer: nobody to give it to
        Assert.Single(page.Sounds);

        (page.Readable, page.TakesSound) = (true, true);
        Assert.True(await page.Look());

        Assert.Equal([(0.4, false), (0.4, false)], page.Sounds);
    }

    // --- A video that was paused in the Popout, on a page that starts it by itself ---

    [Fact]
    public async Task A_pause_comes_once_the_video_plays_and_not_during_an_ad()
    {
        var page = new Page(null, null, pause: true) { NewDocument = true, Started = false, Paused = true };
        Assert.False(await page.Look());
        page.NewDocument = false;
        Assert.False(await page.Look());   // YouTube has not begun yet
        (page.Started, page.Paused, page.Speed) = (true, false, null);   // an ad
        Assert.False(await page.Look());
        Assert.Equal(0, page.Pauses);

        page.Speed = 1;
        Assert.True(await page.Look());

        Assert.Equal(1, page.Pauses);
    }

    [Fact]
    public async Task A_page_that_does_not_start_by_itself_has_the_pause_already()
    {
        var page = new Page(null, null, pause: true) { NewDocument = true, Paused = true };   // it has a picture

        Assert.True(await page.Look());

        Assert.Equal(0, page.Pauses);
    }

    [Theory]
    [InlineData(true, 1)]    // YouTube starts the video behind it
    [InlineData(false, 0)]   // PiPlay has stopped it for the pop-out, and only somebody goes on with it
    public async Task An_ad_that_stands_still_has_the_pause_already_if_it_did_so_at_the_pop_out(bool newPage, int pauses)
    {
        var page = new Page(null, null, pause: true) { NewDocument = newPage, Paused = true, Speed = null };
        Assert.Equal(!newPage, await page.Look());

        (page.NewDocument, page.Paused, page.Speed) = (false, false, 1);
        Assert.True(await page.Look());

        Assert.Equal(pauses, page.Pauses);
    }

    [Fact]
    public async Task Someone_who_plays_it_first_is_not_paused()
    {
        var page = new Page(null, null, pause: true) { NewDocument = true, Started = false, Paused = true };
        Assert.False(await page.Look());

        (page.NewDocument, page.Started, page.Paused, page.PlayPicked) = (false, true, false, true);

        Assert.True(await page.Look());
        Assert.Equal(0, page.Pauses);
    }

    [Fact]
    public async Task Someone_who_plays_it_afterwards_is_not_paused_again()
    {
        var page = new Page(pause: true) { At = 60, HoldsTime = false };
        Assert.False(await page.Look());
        Assert.Equal(1, page.Pauses);

        page.Paused = false;   // with the keyboard's media key, which the page does not see
        Assert.False(await page.Look());

        Assert.Equal(1, page.Pauses);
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
    public async Task A_new_Popout_right_after_the_write_starts_where_somebody_jumped()
    {
        var page = new Page { At = 60 };
        Assert.False(await page.Look());

        (page.At, page.Speed) = (900, 2);
        var state = page.Late.Correct(page.State)!;

        Assert.Equal((900, 2), (state.CurrentTime, state.PlaybackRate));
    }

    [Fact]
    public void A_new_Popout_of_another_video_does_not()
    {
        var page = new Page { Address = $"https://www.youtube.com/watch?v={B}", InPlayer = B, At = 7 };

        Assert.Equal(page.State, page.Late.Correct(page.State));
        Assert.Null(page.Late.Correct(null));
    }
}
