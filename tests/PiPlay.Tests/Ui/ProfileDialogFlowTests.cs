using System.Windows.Controls;
using PiPlay.Models;

namespace PiPlay.Tests;

/// <summary>What the star and the dialogs' answers do to the saved profiles. The dialogs are answered, not shown.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ProfileDialogFlowTests
{
    private const string FirstId = "trackAAAA01";
    private const string SecondId = "trackBBBB02";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    private static PlacementData Place(int x) => new() { X = x, Y = x, Width = 640, Height = 360 };

    private static Profile First() => new()
    {
        Name = "First", Url = Watch(FirstId), AccentColor = "#E24A5B", Presentation = "focused",
        Topmost = true, Bounds = Place(300),
    };

    private sealed class Stage
    {
        public readonly MainWindow Main = new();
        public readonly AppSettings Settings = new() { ActiveProfileName = "First", Profiles = { First() } };
        public SaveProfileRequest? Asked;

        public Stage(string page, bool popout = false)
        {
            Settings.LastUrl = page;
            Settings.Player.Placement = Place(50);
            Main.ReplaceSettingsForTests(Settings);
            if (!popout) return;
            var player = new PlayerWindow(null!, page, true, null, 960, 540);
            Main.HostPlayerForTests(player);
            player.Topmost = true;
            Main.CapturePopoutPlaceForTests = () => Place(80);
        }

        public void Star(Func<SaveProfileRequest, SaveProfileChoice?> answer)
        {
            Main.AskSaveProfile = (_, request) => answer(Asked = request);
            UiInput.Click((Button)Main.FindName("SaveProfileButton"));
        }

        public Profile Named(string name) => Settings.Profiles.Single(p => p.Name == name);
    }

    private static SaveProfileChoice Save(string name, string? color = null, bool picked = false, bool remember = false) =>
        new(false, name, color, picked, remember);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_new_profile_takes_the_Popouts_window_and_pin_only_when_asked(bool popout, bool remember) =>
        StaTestThread.Invoke(() =>
        {
            var stage = new Stage(Watch(SecondId), popout);

            stage.Star(_ => Save("Second", "#2CAECF", remember: remember));

            Assert.Equal(popout, stage.Asked!.Popout is not null);
            Assert.Equal("First", stage.Asked.UpdatableProfile);
            var saved = stage.Named("Second");
            Assert.Equal("#2CAECF", saved.AccentColor);
            Assert.Equal(remember ? true : (bool?)null, saved.Topmost);
            Assert.Equal(remember ? 80 : (int?)null, saved.Bounds?.X);
            Assert.Equal("Second", stage.Settings.ActiveProfileName);
        });

    [Theory]
    [InlineData(false, "#E24A5B")]   // the prefilled color was left alone
    [InlineData(true, "#2CAECF")]
    public void Replacing_keeps_the_old_view_and_window_and_the_color_unless_one_was_picked(bool picked, string color) =>
        StaTestThread.Invoke(() =>
        {
            var stage = new Stage(Watch(SecondId));

            stage.Star(_ => Save("First", "#2CAECF", picked));

            var saved = Assert.Single(stage.Settings.Profiles);
            Assert.Equal(Watch(SecondId), saved.Url);
            Assert.Equal((color, "focused", (bool?)true, 300),
                (saved.AccentColor, saved.Presentation, saved.Topmost, saved.Bounds!.X));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Update_instead_changes_only_the_page(bool popout) => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(SecondId), popout);

        stage.Star(_ => new SaveProfileChoice(true, "First", null, false, false));

        var saved = Assert.Single(stage.Settings.Profiles);
        Assert.Equal(("First", Watch(SecondId), "#E24A5B", "focused", (bool?)true, 300),
            (saved.Name, saved.Url, saved.AccentColor, saved.Presentation, saved.Topmost, saved.Bounds!.X));
    });

    [Fact]
    public void Cancelling_saves_nothing_and_a_page_the_active_profile_holds_offers_no_update() =>
        StaTestThread.Invoke(() =>
        {
            var stage = new Stage(Watch(SecondId));
            stage.Star(_ => null);
            Assert.Single(stage.Settings.Profiles);
            Assert.Equal(Watch(FirstId), stage.Named("First").Url);
        });

    [Fact]
    public void Editing_a_profile_that_is_not_active_previews_no_color() => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(SecondId));
        stage.Settings.Profiles.Add(new Profile { Name = "Other", Url = Watch(SecondId) });
        stage.Main.SourceAddressChangedForTests(Watch(SecondId));
        EditProfileRequest? asked = null;
        stage.Main.AskEditProfile = (_, request) =>
        {
            asked = request;
            return null;
        };

        stage.Star(_ => null);

        Assert.Equal("Other", asked!.Profile.Name);
        Assert.Null(asked.AccentPreview);
        Assert.Equal(2, stage.Settings.Profiles.Count);      // cancelled
    });

    [Fact]
    public void The_star_edits_a_saved_page_with_the_current_defaults() => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(FirstId), popout: true);
        stage.Settings.Player.FocusedPresentation = true;
        EditProfileRequest? asked = null;
        stage.Main.AskEditProfile = (_, request) =>
        {
            asked = request;
            return new EditProfileChoice(null);
        };

        stage.Star(_ => throw new InvalidOperationException("A saved page must not be saved again."));

        Assert.Equal("First", asked!.Profile.Name);
        Assert.True(asked.DefaultFocused);
        Assert.Equal((80, 50), (asked.OpenPopoutPlace!.X, asked.DefaultPlace!.X));
        Assert.NotNull(asked.AccentPreview);                 // the active profile paints the app
        Assert.Empty(stage.Settings.Profiles);               // and the answer was "delete"
        Assert.Null(stage.Settings.ActiveProfileName);
    });
}
