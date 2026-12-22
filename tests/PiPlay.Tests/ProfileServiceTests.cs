using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class ProfileServiceTests
{
    private static AppSettings WithProfiles(params string[] names)
    {
        var s = new AppSettings();
        foreach (var n in names)
            s.Profiles.Add(new Profile { Name = n, Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" });
        return s;
    }

    [Fact]
    public void Find_is_case_insensitive()
    {
        var s = WithProfiles("Lo-fi");
        Assert.NotNull(ProfileService.Find(s, "lo-fi"));
        Assert.NotNull(ProfileService.Find(s, "LO-FI"));
        Assert.Null(ProfileService.Find(s, "jazz"));
    }

    [Fact]
    public void Save_new_appends_and_returns_false()
    {
        var s = WithProfiles();
        var replaced = ProfileService.Save(s, new Profile { Name = "Lo-fi", Url = "https://youtu.be/dQw4w9WgXcQ" });
        Assert.False(replaced);
        Assert.Single(s.Profiles);
    }

    [Fact]
    public void Save_existing_overwrites_by_name_and_returns_true()
    {
        var s = WithProfiles("Lo-fi");
        var replaced = ProfileService.Save(s,
            new Profile { Name = "lo-fi", Url = "https://youtu.be/new12345678", Topmost = true });
        Assert.True(replaced);
        Assert.Single(s.Profiles);
        Assert.Equal("https://youtu.be/new12345678", s.Profiles[0].Url);
    }

    [Fact]
    public void Save_existing_keeps_its_place_in_the_list()
    {
        var s = WithProfiles("A", "B", "C");
        var replaced = ProfileService.Save(s,
            new Profile { Name = "b", Url = "https://youtu.be/new12345678", Topmost = true });

        Assert.True(replaced);
        Assert.Equal(new[] { "A", "b", "C" }, s.Profiles.Select(p => p.Name)); // order kept
        Assert.Equal("https://youtu.be/new12345678", s.Profiles[1].Url);       // still at index 1
        Assert.True(s.Profiles[1].Topmost);
    }

    [Fact]
    public void CreateQuickSaveProfile_preserves_existing_profile_specific_options()
    {
        var bounds = new PlacementData
        {
            X = 10,
            Y = 20,
            Width = 900,
            Height = 560,
            Maximized = true,
            MonitorDeviceName = "DISPLAY1",
            DpiScale = 1.25,
        };
        var existing = new Profile
        {
            Name = "Violet",
            Url = "https://youtu.be/dQw4w9WgXcQ",
            Presentation = "focused",
            AccentColor = "#A78BFA",
            Topmost = false,
            Bounds = bounds,
        };

        var quickSave = ProfileService.CreateQuickSaveProfile(
            existing, "Violet", "https://youtu.be/new12345678", topmost: true, defaultAccentColor: "#3F84C0");

        Assert.Equal("Violet", quickSave.Name);
        Assert.Equal("https://youtu.be/new12345678", quickSave.Url);
        Assert.Equal("focused", quickSave.Presentation);
        Assert.Equal("#A78BFA", quickSave.AccentColor);
        Assert.True(quickSave.Topmost);
        Assert.Same(bounds, quickSave.Bounds);
    }

    [Fact]
    public void CreateQuickSaveProfile_without_a_live_popout_leaves_a_new_profile_unpinned_and_unplaced()
    {
        var quickSave = ProfileService.CreateQuickSaveProfile(
            existing: null, "Fresh", "https://youtu.be/new12345678", topmost: null, defaultBounds: null);

        Assert.Null(quickSave.Topmost);
        Assert.Null(quickSave.Bounds);
    }

    [Fact]
    public void CreateQuickSaveProfile_overwrite_without_a_live_popout_keeps_the_existing_pin_and_bounds()
    {
        var bounds = new PlacementData { X = 10, Y = 20, Width = 900, Height = 560 };
        var existing = new Profile
        {
            Name = "Violet",
            Url = "https://youtu.be/old12345678",
            Topmost = true,
            Bounds = bounds,
        };

        var quickSave = ProfileService.CreateQuickSaveProfile(
            existing, "Violet", "https://youtu.be/new12345678", topmost: null, defaultBounds: null);

        Assert.True(quickSave.Topmost);
        Assert.Same(bounds, quickSave.Bounds);
    }

    [Fact]
    public void Remove_returns_true_only_when_present()
    {
        var s = WithProfiles("Lo-fi");
        Assert.True(ProfileService.Remove(s, "Lo-fi"));
        Assert.False(ProfileService.Remove(s, "Lo-fi"));
        Assert.Empty(s.Profiles);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("#00D4FF", true)]
    [InlineData("#787878", true)]
    [InlineData("#131820", true)]
    [InlineData("not-a-color", false)]
    public void ValidateAccent_accepts_null_or_valid_hex_only(string? accent, bool ok)
    {
        Assert.Equal(ok, ProfileService.ValidateAccent(accent));
    }

    [Fact]
    public void NormalizeAccentForStorage_drops_invalid_and_preserves_valid_hex()
    {
        Assert.Null(ProfileService.NormalizeAccentForStorage(null));
        Assert.Null(ProfileService.NormalizeAccentForStorage("not-a-color"));
        Assert.Equal("#00D4FF", ProfileService.NormalizeAccentForStorage("00d4ff"));

        Assert.Equal("#787878", ProfileService.NormalizeAccentForStorage("#787878"));
        Assert.Equal("#131820", ProfileService.NormalizeAccentForStorage("#131820"));
    }

    // --- Update: position-preserving + collision-aware ---

    [Fact]
    public void Update_changes_url_in_place_and_keeps_position()
    {
        var s = WithProfiles("A", "B", "C");
        var outcome = ProfileService.Update(s, "B",
            new Profile { Name = "B", Url = "https://youtu.be/new12345678" });

        Assert.Equal(ProfileUpdateOutcome.Updated, outcome);
        Assert.Equal(new[] { "A", "B", "C" }, s.Profiles.Select(p => p.Name)); // order kept
        Assert.Equal("https://youtu.be/new12345678", s.Profiles[1].Url);       // still at index 1
    }

    [Fact]
    public void Update_rename_to_free_name_keeps_position()
    {
        var s = WithProfiles("A", "B", "C");
        var outcome = ProfileService.Update(s, "B",
            new Profile { Name = "Beta", Url = "https://youtu.be/dQw4w9WgXcQ" });

        Assert.Equal(ProfileUpdateOutcome.Updated, outcome);
        Assert.Equal(new[] { "A", "Beta", "C" }, s.Profiles.Select(p => p.Name));
    }

    [Fact]
    public void Update_rename_onto_other_profile_reports_conflict_and_does_not_mutate()
    {
        var s = WithProfiles("A", "B", "C");
        var outcome = ProfileService.Update(s, "B",
            new Profile { Name = "c", Url = "https://youtu.be/dQw4w9WgXcQ" }); // collides with "C"

        Assert.Equal(ProfileUpdateOutcome.NameConflict, outcome);
        Assert.Equal(new[] { "A", "B", "C" }, s.Profiles.Select(p => p.Name)); // unchanged
    }

    [Fact]
    public void Update_rename_with_overwrite_removes_collision_and_keeps_position()
    {
        var s = WithProfiles("A", "B", "C");
        var outcome = ProfileService.Update(s, "B",
            new Profile { Name = "A", Url = "https://youtu.be/new12345678" }, overwrite: true);

        // The colliding "A" (collision < index) is removed; the edited profile keeps B's relative slot.
        Assert.Equal(ProfileUpdateOutcome.Updated, outcome);
        Assert.Equal(new[] { "A", "C" }, s.Profiles.Select(p => p.Name));
        Assert.Equal("https://youtu.be/new12345678", ProfileService.Find(s, "A")!.Url);

        // Also cover collision > index: renaming "A" onto "C" removes "C" and keeps slot 0.
        var s2 = WithProfiles("A", "B", "C");
        var outcome2 = ProfileService.Update(s2, "A",
            new Profile { Name = "C", Url = "https://youtu.be/after123456" }, overwrite: true);
        Assert.Equal(ProfileUpdateOutcome.Updated, outcome2);
        Assert.Equal(new[] { "C", "B" }, s2.Profiles.Select(p => p.Name));
        Assert.Equal("https://youtu.be/after123456", ProfileService.Find(s2, "C")!.Url);
    }

    [Fact]
    public void CreateQuickSaveProfile_seeds_default_accent_for_new_profile_and_preserves_existing_null_accent()
    {
        var created = ProfileService.CreateQuickSaveProfile(
            existing: null, "Ambient", "https://youtu.be/dQw4w9WgXcQ", topmost: true, defaultAccentColor: "3f84c0");
        Assert.Equal("#3F84C0", created.AccentColor);

        var invalidDefault = ProfileService.CreateQuickSaveProfile(
            existing: null, "Ambient", "https://youtu.be/dQw4w9WgXcQ", topmost: true, defaultAccentColor: "not-a-color");
        Assert.Null(invalidDefault.AccentColor);

        var colorlessExisting = new Profile
        {
            Name = "Plain",
            Url = "https://youtu.be/dQw4w9WgXcQ",
            AccentColor = null,
        };
        var preservedNull = ProfileService.CreateQuickSaveProfile(
            colorlessExisting, "Plain", "https://youtu.be/new12345678", topmost: false, defaultAccentColor: "#3F84C0");
        Assert.Null(preservedNull.AccentColor);
    }

    [Fact]
    public void ResolveLaunchOverrides_applies_profile_overrides_only_when_target_matches()
    {
        var playerBounds = new PlacementData { X = 100, Y = 100, Width = 960, Height = 540 };
        var profileBounds = new PlacementData { X = 24, Y = 48, Width = 640, Height = 360 };
        var player = new PlayerSettings
        {
            Topmost = true,
            Placement = playerBounds,
        };
        var videoProfile = new Profile
        {
            Name = "Ambient",
            Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            Topmost = false,
            Bounds = profileBounds,
        };

        Assert.Equal((false, profileBounds),
            ProfileService.ResolveLaunchOverrides(videoProfile, "dQw4w9WgXcQ", player));
        Assert.Equal((true, playerBounds),
            ProfileService.ResolveLaunchOverrides(videoProfile, "otherVideo1", player));
        Assert.Equal((true, playerBounds),
            ProfileService.ResolveLaunchOverrides(null, "dQw4w9WgXcQ", player));

        var partialProfile = new Profile
        {
            Name = "Partial",
            Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            Topmost = false,
            Bounds = null,
        };
        Assert.Equal((false, playerBounds),
            ProfileService.ResolveLaunchOverrides(partialProfile, "dQw4w9WgXcQ", player));

        var playlistProfile = new Profile
        {
            Name = "Playlist",
            Url = "https://www.youtube.com/playlist?list=PL0123456789",
            Topmost = false,
            Bounds = profileBounds,
        };
        Assert.Equal((false, profileBounds),
            ProfileService.ResolveLaunchOverrides(playlistProfile, "firstItem01", player, "PL0123456789"));
        Assert.Equal((true, playerBounds),
            ProfileService.ResolveLaunchOverrides(playlistProfile, "firstItem01", player, "PL_OTHER"));
    }

    private static readonly PlacementData DefaultPlace = new() { X = 10, Y = 10, Width = 640, Height = 360 };
    private static readonly PlacementData OwnPlace = new() { X = 20, Y = 20, Width = 800, Height = 450 };
    private static readonly PlacementData LeftAt = new() { X = 30, Y = 30, Width = 960, Height = 540 };

    [Theory]
    // The Popout's owner: none, or a profile with/without its own window and pin.
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void A_closing_Popout_gives_each_value_back_to_where_it_came_from(
        bool hasOwner, bool ownWindow, bool ownPin)
    {
        var profile = new Profile
        {
            Name = "Mine",
            Url = "https://youtu.be/dQw4w9WgXcQ",
            Bounds = ownWindow ? OwnPlace : null,
            Topmost = ownPin ? true : null,
        };
        var settings = new AppSettings { Profiles = { profile } };
        settings.Player.Placement = DefaultPlace;
        settings.Player.Topmost = true;

        var origin = hasOwner ? PopoutOrigin.From(profile) with { Profile = "mine" } : default;
        ProfileService.StorePopoutWindow(settings, origin, topmost: false, LeftAt);

        Assert.Same(ownWindow ? DefaultPlace : LeftAt, settings.Player.Placement);
        Assert.Same(ownWindow ? LeftAt : null, profile.Bounds);
        Assert.Equal(ownPin, settings.Player.Topmost);       // untouched only when the profile sets one
        Assert.Equal(ownPin ? true : (bool?)null, profile.Topmost);
    }

    [Theory]
    [InlineData(true)]     // the profile that supplied them is gone
    [InlineData(false)]    // or no longer has its own window
    public void Values_a_profile_supplied_never_become_the_defaults(bool deleted)
    {
        var settings = new AppSettings();
        if (!deleted) settings.Profiles.Add(new Profile { Name = "Mine", Url = "https://youtu.be/dQw4w9WgXcQ" });
        settings.Player.Placement = DefaultPlace;
        settings.Player.Topmost = true;

        ProfileService.StorePopoutWindow(
            settings, new PopoutOrigin(deleted ? null : "Mine", OwnWindow: true, OwnPin: true), topmost: false, LeftAt);

        Assert.Same(DefaultPlace, settings.Player.Placement);
        Assert.True(settings.Player.Topmost);
        Assert.All(settings.Profiles, p => Assert.Null(p.Bounds));
    }

    [Fact]
    public void A_Popout_without_a_captured_place_keeps_the_stored_ones()
    {
        var profile = new Profile { Name = "Mine", Url = "https://youtu.be/dQw4w9WgXcQ", Bounds = OwnPlace };
        var settings = new AppSettings { Profiles = { profile } };
        settings.Player.Placement = DefaultPlace;

        ProfileService.StorePopoutWindow(settings, PopoutOrigin.From(profile), topmost: false, placement: null);

        Assert.Same(OwnPlace, profile.Bounds);
        Assert.Same(DefaultPlace, settings.Player.Placement);
    }

    [Fact]
    public void Update_unknown_original_returns_NotFound()
    {
        var s = WithProfiles("A", "B");
        var outcome = ProfileService.Update(s, "missing",
            new Profile { Name = "missing", Url = "https://youtu.be/dQw4w9WgXcQ" });

        Assert.Equal(ProfileUpdateOutcome.NotFound, outcome);
        Assert.Equal(new[] { "A", "B" }, s.Profiles.Select(p => p.Name));
    }

    [Fact]
    public void QuickSave_captures_bounds_and_MatchesTarget_tracks_playlist_across_items()
    {
        var bounds = new PlacementData { X = 120, Y = 80, Width = 800, Height = 450 };
        var profile = ProfileService.CreateQuickSaveProfile(
            existing: null,
            name: "Night Mix",
            url: "https://www.youtube.com/watch?v=first000001&list=PLmix123456",
            topmost: true,
            defaultBounds: bounds);

        Assert.NotNull(profile.Bounds);
        Assert.Equal(800, profile.Bounds!.Width);
        Assert.True(ProfileService.MatchesTarget(profile, "second00002", "PLmix123456"));
        Assert.False(ProfileService.MatchesTarget(profile, "second00002", "PLother99999"));
    }
}
