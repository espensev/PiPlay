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
        public List<(int? Seconds, double? Rate)> Asked { get; } = [];

        public PlayerState? State => !Readable ? null : new(At, Paused: false, Duration: 635, Volume: 1, Muted: false, PlaybackRate: 1)
        {
            DocumentUrl = Address,
            VideoId = InPlayer,
        };

        public Task<bool> Look(LateSeek late) => late.TryFinishAsync(Address, () => Task.FromResult(State), (seconds, rate) =>
        {
            Asked.Add((seconds, rate));
            return Task.FromResult(TakesTime);
        });
    }

    private static readonly LateSeek Late = new(A, Seconds: 200, PlaybackRate: 1.5);

    [Fact]
    public async Task It_waits_until_the_page_takes_the_position_and_is_done_then()
    {
        var page = new Page { TakesTime = false };   // the page's own guard: an ad is showing
        Assert.False(await page.Look(Late));
        Assert.False(await page.Look(Late));

        page.TakesTime = true;
        Assert.True(await page.Look(Late));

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

        Assert.True(await page.Look(Late));

        Assert.Empty(page.Asked);
    }

    [Fact]
    public async Task It_leaves_the_video_before_alone()
    {
        // Back on A by address, while the player still goes on with B.
        var page = new Page { InPlayer = B };
        Assert.False(await page.Look(Late));
        Assert.Empty(page.Asked);

        page.InPlayer = A;
        Assert.True(await page.Look(Late));
    }

    [Fact]
    public async Task It_waits_while_the_page_is_loading()
    {
        var page = new Page { Readable = false };

        Assert.False(await page.Look(Late));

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

        Assert.True(await page.Look(Late));

        Assert.Equal((seeksTo, 1.5), Assert.Single(page.Asked));
    }

    [Fact]
    public void A_new_Popout_takes_over_the_position_that_was_still_waiting()
    {
        var page = new Page { At = 0 };

        var state = Late.Correct(page.State)!;

        Assert.Equal((200, 1.5), (state.CurrentTime, state.PlaybackRate));
        Assert.Equal((page.State!.Volume, page.State.DocumentUrl, page.State.VideoId), (state.Volume, state.DocumentUrl, state.VideoId));
        Assert.Equal((0, 1), (new LateSeek(A, null, null).Correct(page.State)!.CurrentTime, new LateSeek(A, null, null).Correct(page.State)!.PlaybackRate));
    }

    [Fact]
    public void A_new_Popout_of_another_video_does_not()
    {
        var page = new Page { Address = $"https://www.youtube.com/watch?v={B}", InPlayer = B, At = 7 };

        Assert.Equal(page.State, Late.Correct(page.State));
        Assert.Null(Late.Correct(null));
    }
}
