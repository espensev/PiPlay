using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>
/// When the profile panel closes, where the keyboard is, and what a save or edit leaves on disk and in
/// the Popout's keeping. Windows are never shown; the events a shown one raises are raised here.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ProfileGuardTests
{
    private const string FirstId = "trackAAAA01";
    private const string SecondId = "trackBBBB02";
    private const string Home = "https://www.youtube.com/";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    private static PlacementData Place(int x) => new() { X = x, Y = x, Width = 640, Height = 360 };

    private sealed class Stage
    {
        public readonly MainWindow Main = new();
        public readonly AppSettings Settings = new()
        {
            ActiveProfileName = "First",
            Profiles = { new Profile { Name = "First", Url = Watch(FirstId), Bounds = Place(300) } },
        };
        public PlayerWindow? Player;

        public Stage(string page)
        {
            Settings.LastUrl = page;
            Settings.Player.Placement = Place(50);
            Main.ReplaceSettingsForTests(Settings);
        }

        /// <summary>A Popout launched from the default window.</summary>
        public void PopOut(string page)
        {
            Player = new PlayerWindow(null!, page, false, null, 960, 540);
            Main.ResolveLaunchWindow(SecondId, playlistId: null);
            Main.HostPlayerForTests(Player);
            Main.CapturePopoutPlaceForTests = () => Place(80);
        }

        public T Find<T>(string name) => (T)Main.FindName(name);
    }

    private static void Raise(object target, string method, params object?[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

    private static SaveProfileChoice Save(string name, bool remember = false) => new(false, name, null, false, remember);

    // --- The panel does not outlive its place ---

    private static (Stage Stage, Button Button, Popup Popup) Opened()
    {
        var stage = new Stage(Watch(FirstId));
        var button = stage.Find<Button>("ProfilesButton");
        UiInput.Click(button);
        Assert.NotNull(button.Tag);
        return (stage, button, stage.Find<Popup>("ProfilesPopup"));
    }

    private static void AssertClosed(Button button, Popup popup)
    {
        Assert.Null(button.Tag);
        Assert.True(button.IsHitTestVisible);
        Assert.False(popup.ReadLocalValue(Popup.IsOpenProperty) is true);
    }

    [Theory]
    [InlineData("OnDeactivated")]
    [InlineData("OnLocationChanged")]
    [InlineData("OnStateChanged")]
    public void The_panel_closes_when_its_window_leaves(string happening) => StaTestThread.Invoke(() =>
    {
        var (stage, button, popup) = Opened();

        Raise(stage.Main, happening, EventArgs.Empty);

        AssertClosed(button, popup);
    });

    [Fact]
    public void The_panel_closes_when_its_window_is_resized() => StaTestThread.Invoke(() =>
    {
        var (stage, button, popup) = Opened();
        var changed = (SizeChangedEventArgs)Activator.CreateInstance(typeof(SizeChangedEventArgs),
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            [stage.Main, new SizeChangedInfo(stage.Main, new Size(800, 600), true, false)], null)!;
        changed.RoutedEvent = FrameworkElement.SizeChangedEvent;

        stage.Main.RaiseEvent(changed);

        AssertClosed(button, popup);
    });

    [Fact]
    public void A_click_elsewhere_closes_the_panel_and_frees_the_button() => StaTestThread.Invoke(() =>
    {
        var (_, button, popup) = Opened();

        popup.SetCurrentValue(Popup.IsOpenProperty, false);   // what StaysOpen="False" does
        Raise(popup, "OnClosed", EventArgs.Empty);

        AssertClosed(button, popup);
    });

    [Fact]
    public void Opening_puts_the_keyboard_in_the_list_and_leaving_it_closes_the_panel() => StaTestThread.Invoke(() =>
    {
        var (stage, button, popup) = Opened();
        var panel = stage.Find<ProfilePanel>("ProfilePanel");
        Assert.True(((ListBox)panel.FindName("List")).MaxHeight < double.PositiveInfinity);
        popup.Child = null;                                   // give it a place where focus can land
        using var source = UiInput.Hidden(panel);

        Raise(popup, "OnOpened", EventArgs.Empty);
        Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);
        Assert.True(panel.IsKeyboardFocusWithin);

        var elsewhere = new TextBox();
        using var other = UiInput.Hidden(elsewhere);
        elsewhere.Focus();                                    // F6 to the address box, a click, Alt+Tab

        Assert.False(panel.IsKeyboardFocusWithin);
        AssertClosed(button, popup);
    });

    // --- The star and Save ---

    [Fact]
    public void The_star_is_off_while_the_Popout_shows_Home() => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(FirstId));
        stage.PopOut(Watch(FirstId));
        stage.Player!.TrackReturnIdentity(Watch(FirstId));   // as a launch knows its video
        var star = stage.Find<Button>("SaveProfileButton");
        Assert.True(stage.Find<LineIcon>("SaveProfileIcon").IsFilled);

        // YouTube's own Home link: the address moves, the last video stays behind for the return.
        typeof(PlayerWindow).GetField("_currentUrl", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(stage.Player, Home);
        stage.Main.SelectProfileForTests("First");

        Assert.False(star.IsEnabled);
        Assert.False(stage.Find<LineIcon>("SaveProfileIcon").IsFilled);
        Assert.Equal("Open a video, playlist or channel to save it", star.ToolTip);
    });

    [Fact]
    public void The_Popouts_Save_edits_a_page_that_is_already_saved() => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Home);
        stage.PopOut(Watch(FirstId));
        var edited = new List<string>();
        stage.Main.AskEditProfile = (_, request) =>
        {
            edited.Add(request.Profile.Name);
            return null;
        };
        stage.Main.AskSaveProfile = (_, _) => throw new InvalidOperationException("The page is saved already.");

        Raise(stage.Player!, "HandleWindowAction", PlayerFirstSurfaceProtocol.ActionSaveProfile);
        stage.Player!.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        Assert.Equal(["First"], edited);
    });

    [Theory]
    [InlineData("update")]   // "Update instead"
    [InlineData("replace")]  // saved over it, window and pin not remembered
    public void A_save_without_the_Popouts_window_keeps_the_profiles_own(string how) => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Home);
        stage.PopOut(Watch(SecondId));
        stage.Main.AskSaveProfile = (_, _) =>
            how == "update" ? new SaveProfileChoice(true, "First", null, false, false) : Save("First");
        UiInput.Click(stage.Find<Button>("SaveProfileButton"));
        Assert.Equal(Watch(SecondId), stage.Settings.Profiles[0].Url);

        _ = new System.Windows.Interop.WindowInteropHelper(stage.Player!).EnsureHandle();
        stage.Main.Close();

        Assert.Equal(300, stage.Settings.Profiles[0].Bounds!.X);
    });

    [Fact]
    public void A_save_with_the_Popouts_window_takes_the_Popout_over() => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Home);
        stage.PopOut(Watch(SecondId));
        stage.Main.AskSaveProfile = (_, _) => Save("Second", remember: true);
        UiInput.Click(stage.Find<Button>("SaveProfileButton"));
        Assert.Equal(80, stage.Settings.Profiles[1].Bounds!.X);

        _ = new System.Windows.Interop.WindowInteropHelper(stage.Player!).EnsureHandle();
        var last = WindowPlacementService.TryCapture(stage.Player!)!;   // it closes somewhere else
        stage.Main.Close();

        var kept = stage.Settings.Profiles[1].Bounds!;
        Assert.Equal((last.X, last.Y, last.Width, last.Height), (kept.X, kept.Y, kept.Width, kept.Height));
        Assert.Equal(80, stage.Settings.Player.Placement!.X);   // the default window keeps the place it had
    });

    [Fact]
    public void Update_instead_is_offered_only_when_the_active_profile_holds_another_page() =>
        StaTestThread.Invoke(() =>
        {
            foreach (var (page, offered) in new[] { (Watch(FirstId), (string?)null), (Watch(SecondId), "First") })
            {
                var stage = new Stage(page);
                SaveProfileRequest? asked = null;
                stage.Main.AskSaveProfile = (_, request) =>
                {
                    asked = request;
                    return null;
                };

                Raise(stage.Main, "SaveProfileCoreAsync", stage.Main);

                Assert.Equal(offered, asked!.UpdatableProfile);
            }
        });

    // --- What reaches settings.json ---

    [Theory]
    [InlineData("save")]
    [InlineData("update")]   // "Update instead"
    [InlineData("edit")]
    [InlineData("delete")]
    public void A_failed_write_changes_nothing_and_says_so(string change) => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(change is "edit" or "delete" ? FirstId : SecondId));
        stage.Main.AskSaveProfile = (_, _) =>
            change == "update" ? new SaveProfileChoice(true, "First", null, false, false) : Save("Second");
        stage.Main.AskEditProfile = (_, _) =>
            new EditProfileChoice(change == "delete" ? null : new Profile { Name = "Renamed", Url = Watch(SecondId) });
        var said = new List<string>();
        stage.Main.WarnNotSaved = (_, why) => said.Add(why);

        using (new FileStream(AppPaths.SettingsFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            UiInput.Click(stage.Find<Button>("SaveProfileButton"));

        void OnlyFirstIsLeft(AppSettings settings)
        {
            var only = Assert.Single(settings.Profiles);
            Assert.Equal(("First", Watch(FirstId)), (only.Name, only.Url));
            Assert.Equal("First", settings.ActiveProfileName);
        }
        Assert.Equal([SettingsService.NotWritten], said);
        OnlyFirstIsLeft(stage.Settings);
        Assert.Equal("First", stage.Find<TextBlock>("ProfilesButtonText").Text);

        stage.Main.Close();   // which writes the rest

        OnlyFirstIsLeft(new SettingsService().Load());
    });

    [Theory]
    [InlineData("edit")]
    [InlineData("delete")]
    public void After_a_failed_write_the_Popout_still_belongs_to_its_profile(string change) => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(FirstId));
        stage.Player = new PlayerWindow(null!, Watch(FirstId), false, null, 960, 540);
        stage.Main.ResolveLaunchWindow(FirstId, playlistId: null);
        stage.Main.HostPlayerForTests(stage.Player);
        var first = stage.Settings.Profiles[0];

        using (new FileStream(AppPaths.SettingsFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(change == "delete"
                ? stage.Main.DeleteProfile(first)
                : stage.Main.ApplyProfileEdit(first, new Profile { Name = "Renamed", Url = first.Url }, () => true));
        }

        // Its window goes back to the profile, not to the default one.
        _ = new System.Windows.Interop.WindowInteropHelper(stage.Player).EnsureHandle();
        stage.Player.Close();
        Assert.NotEqual(300, stage.Settings.Profiles[0].Bounds!.X);
        Assert.Equal(50, stage.Settings.Player.Placement!.X);
    });

    [Theory]
    [InlineData("open")]
    [InlineData("save")]
    [InlineData("update")]
    [InlineData("edit")]
    [InlineData("delete")]
    public void A_change_to_the_profiles_is_on_disk_at_once(string change) => StaTestThread.Invoke(() =>
    {
        var stage = new Stage(Watch(SecondId));
        var other = new Profile { Name = "Other", Url = Watch(FirstId) };
        stage.Settings.Profiles.Add(other);
        Assert.True(new SettingsService().Save(stage.Settings));
        stage.Main.AskSaveProfile = (_, _) =>
            change == "update" ? new SaveProfileChoice(true, "First", null, false, false) : Save("Second");
        var first = stage.Settings.Profiles[0];

        switch (change)
        {
            case "open": stage.Main.OpenProfile(other); break;
            case "edit":
                stage.Main.ApplyProfileEdit(first, new Profile { Name = "Renamed", Url = first.Url }, () => true);
                break;
            case "delete": stage.Main.DeleteProfile(first); break;
            default: UiInput.Click(stage.Find<Button>("SaveProfileButton")); break;
        }

        var onDisk = new SettingsService().Load();
        Assert.Equal(
            change switch
            {
                "open" => "Other: First, Other",
                "save" => "Second: First, Other, Second",
                "update" => "First: First, Other",
                "edit" => "Renamed: Renamed, Other",
                _ => ": Other",
            },
            $"{onDisk.ActiveProfileName}: {string.Join(", ", onDisk.Profiles.Select(p => p.Name))}");
        if (change == "update") Assert.Equal(Watch(SecondId), onDisk.Profiles[0].Url);
    });
}
