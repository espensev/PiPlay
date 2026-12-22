using System.Windows;
using System.Windows.Interop;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// Which window the Popout opens in, moves to and leaves its place in as profiles take it over
/// (spec 17). No window is shown.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class PopoutWindowOwnerTests
{
    private const string PlainId = "trackAAAA01";
    private const string OwnId = "trackBBBB02";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    private static PlacementData Place(int x) => new() { X = x, Y = x, Width = 640, Height = 360 };

    private sealed class Stage
    {
        public required MainWindow Main;
        public required PlayerWindow Player;
        public required AppSettings Settings;
        public readonly Profile Plain = new() { Name = "Plain", Url = Watch(PlainId) };
        public readonly Profile Own = new() { Name = "Own", Url = Watch(OwnId), Bounds = Place(300), Topmost = true };

        /// <summary>Where the Popout is now.</summary>
        public PlacementData At = Place(100);
    }

    /// <summary>A Popout launched on <paramref name="videoId"/> while <paramref name="active"/> is the active profile.</summary>
    private static Stage Launch(string videoId, string? active)
    {
        var settings = new AppSettings { ActiveProfileName = active };
        settings.Player.Placement = Place(50);
        settings.Player.Topmost = false;
        var main = new MainWindow();
        var player = new PlayerWindow(null!, Watch(videoId), false, null, 960, 540);
        var stage = new Stage { Main = main, Player = player, Settings = settings };
        settings.Profiles = [stage.Plain, stage.Own];
        main.ReplaceSettingsForTests(settings);
        main.ResolveLaunchWindow(videoId, playlistId: null);
        main.HostPlayerForTests(player);
        main.CapturePopoutPlaceForTests = () => stage.At;
        return stage;
    }

    private static void Open(Stage stage, Profile profile) =>
        stage.Main.OpenProfile(profile);

    [Fact]
    public void Leaving_a_profile_with_its_own_window_returns_the_Popout_to_the_default_window() =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(OwnId, "Own");
            var defaultPlace = stage.Settings.Player.Placement;

            Open(stage, stage.Plain);

            Assert.Same(stage.At, stage.Own.Bounds);                        // the owner learns where it was left
            Assert.Same(defaultPlace, stage.Settings.Player.Placement);     // and the default is not touched
            Assert.Same(defaultPlace, stage.Main.LastPopoutMoveForTests);
            Assert.False(stage.Settings.Player.Topmost);                    // its pin was its own
        });

    [Fact]
    public void Moving_to_a_profile_with_its_own_window_saves_the_default_window_first() =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(PlainId, "Plain");
            var ownPlace = stage.Own.Bounds;

            Open(stage, stage.Own);

            Assert.Same(stage.At, stage.Settings.Player.Placement);
            Assert.Same(ownPlace, stage.Own.Bounds);
            Assert.Same(ownPlace, stage.Main.LastPopoutMoveForTests);
            Assert.True(stage.Player.Topmost);                              // what its row says
            Assert.False(stage.Settings.Player.Topmost);
        });

    [Fact]
    public void Between_two_profiles_without_their_own_window_the_Popout_stays_put() => StaTestThread.Invoke(() =>
    {
        var stage = Launch(OwnId, active: null);
        stage.Own.Bounds = null;

        Open(stage, stage.Plain);

        Assert.Null(stage.Main.LastPopoutMoveForTests);
        Assert.Same(stage.At, stage.Settings.Player.Placement);
    });

    [Fact]
    public void Opening_the_owner_again_reapplies_its_pin_without_moving_the_Popout() => StaTestThread.Invoke(() =>
    {
        var stage = Launch(OwnId, "Own");
        stage.Player.Topmost = false;   // the Popout's pin button

        Open(stage, stage.Own);

        Assert.Null(stage.Main.LastPopoutMoveForTests);
        Assert.True(stage.Player.Topmost);
        Assert.True(stage.Own.Topmost);
        Assert.Same(stage.At, stage.Own.Bounds);
    });

    [Fact]
    public void A_launch_with_no_matching_profile_writes_back_to_the_default_window() => StaTestThread.Invoke(() =>
    {
        var stage = Launch(PlainId, "Own");   // the active profile holds another video
        var ownPlace = stage.Own.Bounds;

        Open(stage, stage.Plain);

        Assert.Same(stage.At, stage.Settings.Player.Placement);
        Assert.Same(ownPlace, stage.Own.Bounds);
    });

    private static Profile Edited(Profile p, bool? topmost, PlacementData? bounds) =>
        new() { Name = p.Name, Url = p.Url, AccentColor = p.AccentColor, Topmost = topmost, Bounds = bounds };

    /// <summary>What closing the Popout leaves as the default window.</summary>
    private static (PlacementData? Placement, bool Topmost) Defaults(Stage stage) =>
        (stage.Settings.Player.Placement, stage.Settings.Player.Topmost);

    private static void Close(Stage stage)
    {
        _ = new WindowInteropHelper(stage.Player).EnsureHandle();
        stage.Main.Close();
    }

    [Theory]
    [InlineData(true)]    // Window set back to Default
    [InlineData(false)]   // Pin set back to Default
    public void A_value_the_owner_supplied_does_not_become_the_default_when_edited_away(bool window) =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(OwnId, "Own");
            stage.Player.Topmost = true;   // as the launch pins it
            var before = Defaults(stage);

            stage.Main.ApplyProfileEdit(stage.Own,
                Edited(stage.Own, window ? true : null, window ? null : stage.Own.Bounds), () => true);
            Close(stage);

            if (window) Assert.Same(before.Placement, stage.Settings.Player.Placement);
            Assert.False(stage.Settings.Player.Topmost);
        });

    [Fact]
    public void Saving_the_page_as_a_profile_without_its_window_leaves_the_default_window_alone() =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(OwnId, "Own");
            var before = Defaults(stage);

            Assert.True(stage.Main.StoreSavedProfile(
                "Second", Watch(OwnId), topmost: null, bounds: null, color: null, colorPicked: false));
            var afterSave = stage.Own.Bounds;
            Close(stage);

            Assert.Same(stage.At, afterSave);                       // the old owner kept where it was
            Assert.Equal(before, Defaults(stage));
            Assert.Null(stage.Settings.Profiles.Single(p => p.Name == "Second").Bounds);
        });

    [Theory]
    [InlineData("Plain")]
    [InlineData("Own")]
    public void A_deleted_owner_still_says_which_window_the_place_came_from(string owner) =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(owner == "Own" ? OwnId : PlainId, owner);
            var before = Defaults(stage);

            stage.Main.DeleteProfile(owner == "Own" ? stage.Own : stage.Plain);
            Close(stage);

            if (owner == "Own") Assert.Equal(before, Defaults(stage));
            else Assert.NotSame(before.Placement, stage.Settings.Player.Placement);
        });

    [Fact]
    public void Use_open_Popout_on_the_owner_sends_its_place_to_the_profile() => StaTestThread.Invoke(() =>
    {
        var stage = Launch(PlainId, "Plain");
        var before = Defaults(stage);

        stage.Main.ApplyProfileEdit(stage.Plain, Edited(stage.Plain, null, stage.At), () => true);
        Close(stage);

        Assert.Same(before.Placement, stage.Settings.Player.Placement);
        var stored = stage.Settings.Profiles.Single(p => p.Name == "Plain").Bounds;
        Assert.NotNull(stored);
        Assert.NotSame(stage.At, stored);                           // the place it closed at
    });

    [Fact]
    public void A_renamed_owner_still_takes_the_Popouts_place() => StaTestThread.Invoke(() =>
    {
        var stage = Launch(OwnId, "Own");
        var renamed = new Profile
        {
            Name = "Renamed", Url = stage.Own.Url, Topmost = stage.Own.Topmost, Bounds = stage.Own.Bounds,
        };

        var before = renamed.Bounds;
        stage.Main.ApplyProfileEdit(stage.Own, renamed, () => true);
        Close(stage);

        Assert.NotSame(before, stage.Settings.Profiles.Single(p => p.Name == "Renamed").Bounds);
    });

    [Fact]
    public void Opening_the_owner_again_after_it_dropped_its_window_returns_to_the_default() =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(OwnId, "Own");
            var defaultPlace = stage.Settings.Player.Placement;
            var edited = Edited(stage.Own, stage.Own.Topmost, null);
            stage.Main.ApplyProfileEdit(stage.Own, edited, () => true);

            Open(stage, edited);

            Assert.Same(defaultPlace, stage.Main.LastPopoutMoveForTests);
            Assert.Same(defaultPlace, stage.Settings.Player.Placement);
        });

    [Fact]
    public void No_profile_leaves_the_Popout_with_its_owner() => StaTestThread.Invoke(() =>
    {
        var stage = Launch(OwnId, "Own");
        var before = Defaults(stage);
        var ownPlace = stage.Own.Bounds;

        stage.Main.OpenProfile(null);
        Close(stage);

        Assert.Same(before.Placement, stage.Settings.Player.Placement);
        Assert.NotSame(ownPlace, stage.Own.Bounds);
    });

    [Theory]
    [InlineData(true)]    // the owner is deleted, and its name is used again
    [InlineData(false)]   // another profile is renamed over it
    public void A_profile_that_takes_the_owners_name_gets_nothing_from_the_Popout(bool deleted) =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(OwnId, "Own");
            var theirs = Place(700);
            if (deleted) stage.Main.DeleteProfile(stage.Own);

            stage.Main.ApplyProfileEdit(stage.Plain,
                new Profile { Name = "Own", Url = stage.Plain.Url, Bounds = theirs }, () => true);
            Close(stage);

            Assert.Same(theirs, Assert.Single(stage.Settings.Profiles).Bounds);
        });

    [Theory]
    [InlineData("Own")]
    [InlineData("Plain")]
    public void Closing_the_Popout_at_shutdown_stores_its_place_with_its_owner(string owner) =>
        StaTestThread.Invoke(() =>
        {
            var stage = Launch(owner == "Own" ? OwnId : PlainId, owner);
            _ = new WindowInteropHelper(stage.Player).EnsureHandle();
            var before = owner == "Own" ? stage.Settings.Player.Placement : stage.Own.Bounds;
            var at = WindowPlacementService.TryCapture(stage.Player)!;

            stage.Main.Close();

            var stored = owner == "Own" ? stage.Own.Bounds! : stage.Settings.Player.Placement!;
            Assert.Equal((at.X, at.Y, at.Width, at.Height), (stored.X, stored.Y, stored.Width, stored.Height));
            Assert.Same(before, owner == "Own" ? stage.Settings.Player.Placement : stage.Own.Bounds);
        });
}
