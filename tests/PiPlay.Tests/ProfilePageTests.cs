using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class ProfilePageTests
{
    private const string Watch = "https://www.youtube.com/watch?v=";
    private const string A = "dQw4w9WgXcQ";
    private const string B = "jNQXAC9IVRw";

    [Theory]
    [InlineData(Watch + A, ProfilePageKind.Video)]
    [InlineData("https://youtu.be/" + A, ProfilePageKind.Video)]
    [InlineData("https://www.youtube.com/shorts/" + A, ProfilePageKind.Video)]
    [InlineData("https://www.youtube.com/playlist?list=PL1234567890", ProfilePageKind.Playlist)]
    [InlineData(Watch + A + "&list=PL1234567890", ProfilePageKind.Playlist)]
    [InlineData(Watch + A + "&list=RD" + A + "&start_radio=1", ProfilePageKind.Mix)]
    [InlineData(Watch + A + "&list=RDMM" + A, ProfilePageKind.Mix)]
    [InlineData("https://www.youtube.com/playlist?list=RDCLAK5uy_abcdefghijk", ProfilePageKind.Playlist)]   // a curated list
    [InlineData("https://www.youtube.com/@SomeCreator", ProfilePageKind.Channel)]
    [InlineData("https://www.youtube.com/@SomeCreator/videos", ProfilePageKind.Channel)]
    [InlineData("https://www.youtube.com/channel/UC1234567890", ProfilePageKind.Channel)]
    [InlineData("https://www.youtube.com/channel", ProfilePageKind.Page)]
    [InlineData("https://www.youtube.com/results?search_query=lofi", ProfilePageKind.Search)]
    [InlineData("https://www.youtube.com/feed/subscriptions", ProfilePageKind.Page)]
    [InlineData("https://music.youtube.com/", ProfilePageKind.Page)]
    [InlineData("https://www.youtube.com/", ProfilePageKind.Home)]
    [InlineData("https://www.youtube.com/?gl=NO", ProfilePageKind.Home)]
    [InlineData("https://example.com/", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Names_what_an_address_opens(string? url, ProfilePageKind? expected) =>
        Assert.Equal(expected, ProfilePage.KindOf(url));

    [Theory]
    [InlineData(Watch + A, true)]
    [InlineData("https://www.youtube.com/@SomeCreator", true)]
    [InlineData("https://www.youtube.com/results?search_query=lofi", true)]
    [InlineData("https://www.youtube.com/", false)]
    [InlineData("https://example.com/", false)]
    [InlineData(null, false)]
    public void Everything_but_home_can_be_saved(string? url, bool expected) =>
        Assert.Equal(expected, ProfilePage.IsSavable(url));

    [Theory]
    // A single video, whatever else the open address carries.
    [InlineData(Watch + A, Watch + A + "&t=90s", true)]
    [InlineData(Watch + A, "https://youtu.be/" + A, true)]
    [InlineData(Watch + A, Watch + A + "&list=RD" + A, true)]
    [InlineData(Watch + A, Watch + B, false)]
    // A list stays the same page while its tracks advance.
    [InlineData(Watch + A + "&list=PL1234567890", Watch + B + "&list=PL1234567890&index=4", true)]
    [InlineData(Watch + A + "&list=PL1234567890", "https://www.youtube.com/playlist?list=PL1234567890", true)]
    [InlineData(Watch + A + "&list=PL1234567890", Watch + A, false)]
    [InlineData(Watch + A + "&list=PL1234567890", Watch + A + "&list=PL0987654321", false)]
    // A channel, on any of its tabs.
    [InlineData("https://www.youtube.com/@SomeCreator", "https://www.youtube.com/@somecreator/videos", true)]
    [InlineData("https://www.youtube.com/@SomeCreator", "https://www.youtube.com/@OtherCreator", false)]
    [InlineData("https://www.youtube.com/channel/UC1234567890", "https://www.youtube.com/channel/UC1234567890/about", true)]
    // Any other page needs the same address.
    [InlineData("https://www.youtube.com/results?search_query=lofi", "https://www.youtube.com/results?search_query=lofi", true)]
    [InlineData("https://www.youtube.com/results?search_query=lofi", "https://www.youtube.com/results?search_query=jazz", false)]
    [InlineData("https://www.youtube.com/feed/subscriptions", "https://www.youtube.com/feed/subscriptions/", true)]
    [InlineData("https://www.youtube.com/", "https://music.youtube.com/", false)]
    [InlineData("https://www.youtube.com/@SomeCreator", Watch + A, false)]
    [InlineData("https://www.youtube.com/@SomeCreator", null, false)]
    [InlineData("not an address", "not an address", false)]
    public void Matches_the_saved_page_to_the_open_one(string saved, string? current, bool expected) =>
        Assert.Equal(expected, ProfilePage.IsSamePage(saved, current));

    [Fact]
    public void Finds_the_profile_that_holds_the_open_page()
    {
        var video = new Profile { Name = "Song", Url = Watch + A };
        var list = new Profile { Name = "List", Url = Watch + B + "&list=PL1234567890" };
        var other = new Profile { Name = "Other", Url = "https://www.youtube.com/@SomeCreator" };
        Profile[] all = [video, other, list];
        const string open = Watch + A + "&list=PL1234567890";

        Assert.Same(list, ProfilePage.FindSaved(all, open, active: null));    // the list keeps playing
        Assert.Same(video, ProfilePage.FindSaved(all, open, active: video));  // the active one wins
        Assert.Same(list, ProfilePage.FindSaved(all, open, active: other));   // unless it is another page
        Assert.Null(ProfilePage.FindSaved(all, "https://www.youtube.com/", active: null));
    }

    [Fact]
    public void Describes_what_a_profile_opens_and_overrides()
    {
        const string mix = Watch + A + "&list=RD" + A;
        Assert.Equal("Mix", ProfilePage.Describe(new Profile { Url = mix }));
        Assert.Equal("Mix · Focused · On top · Own window", ProfilePage.Describe(new Profile
        {
            Url = mix, Presentation = "focused", Topmost = true, Bounds = new PlacementData(),
        }));
        Assert.Equal("Video · Standard · Not on top",
            ProfilePage.Describe(new Profile { Url = Watch + A, Presentation = "standard", Topmost = false }));

        // Nothing pops out from a channel page, so Popout overrides have no say in what opening it does.
        Assert.Equal("Channel · Opens in this window", ProfilePage.Describe(new Profile
        {
            Url = "https://www.youtube.com/@SomeCreator", Presentation = "focused", Topmost = true,
        }));
        Assert.Equal("Address not supported", ProfilePage.Describe(new Profile { Url = "https://example.com/" }));
    }

    [Theory]
    [InlineData("Slowdown 24/7 \u2014 lo-fi beats to relax/study to", "Slowdown 24/7")]
    [InlineData("Morning set \u2013 part 2 | Studio", "Morning set")]
    [InlineData("Talk | Conf \u2022 2026", "Talk")]
    [InlineData("Radio \u00B7 live", "Radio")]
    [InlineData("Artist - Song (Official Video)", "Artist - Song")]
    [InlineData("Artist - Song [4K]", "Artist - Song")]
    [InlineData("(Full album)", "(Full album)")]
    [InlineData("A | Longer part | tail", "A | Longer part")]
    [InlineData("one two three four five six seven eight nine ten", "one two three four five six seven eight")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz", "abcdefghijklmnopqrstuvwxyzabcdefghijklmn")]
    [InlineData("Song (Live (2020))", "Song")]
    [InlineData("Song [Live [HD]]", "Song")]
    [InlineData("Mix (chill | study) radio", "Mix (chill | study) radio")]
    [InlineData("[4K | 60FPS] Walking in Tokyo | Night", "[4K | 60FPS] Walking in Tokyo")]
    [InlineData("(1 HOUR \u2013 no ads) Rain sounds", "(1 HOUR \u2013 no ads) Rain sounds")]
    [InlineData("Radio (live | today", "Radio")]
    [InlineData("Why does it rain on me :( (Official Video)", "Why does it rain on me :(")]
    [InlineData("miss you :-( | lofi mix", "miss you :-(")]
    [InlineData("(happy :) songs | all day) Mix", "(happy :) songs | all day) Mix")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklm\U0001F3B5xyz", "abcdefghijklmnopqrstuvwxyzabcdefghijklm")]
    [InlineData("A long enough opening (and then a very long remark)", "A long enough opening")]
    [InlineData("(Everything inside one very long remark that goes on", "Everything inside one very long remark")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void SuggestName_keeps_the_part_of_a_title_worth_reading(string? title, string expected) =>
        Assert.Equal(expected, ProfilePage.SuggestName(title));
}
