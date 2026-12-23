using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>The color offered for a new profile once every curated color is taken.</summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class ProfileColorSuggestionTests
{
    private static readonly string[] Offered = [.. ThemeCatalog.AccentOptions.Select(o => o.HexColor)
        .Where(c => c != ThemeCatalog.DefaultAccentColor)];

    private static string Suggest(params string?[] taken)
    {
        var settings = new AppSettings();
        settings.Profiles.AddRange(taken.Select((color, i) => new Profile { Name = $"{i}", Url = "https://www.youtube.com/", AccentColor = color }));
        return ProfileAccentService.PickDistinctProfileAccent(settings);
    }

    [Fact]
    public void It_is_the_one_the_fewest_profiles_have()
    {
        Assert.Equal(Offered[0], Suggest(Offered));
        Assert.Equal(Offered[2], Suggest([.. Offered, Offered[0], Offered[1], Offered[4]]));
        Assert.Equal(Offered[5], Suggest([.. Offered[..5], .. Offered[..5], Offered[5].ToLowerInvariant()]));
    }

    /// <summary>Neither profiles without a color nor colors of the user's own use one up.</summary>
    [Fact]
    public void Other_profiles_do_not_count() =>
        Assert.Equal(Offered[1], Suggest(null, null, "#123456", "not a color", Offered[0]));
}
