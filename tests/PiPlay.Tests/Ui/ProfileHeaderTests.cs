using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>The profile button, its panel and the star on the Source header.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class ProfileHeaderTests
{
    private const string FirstId = "trackAAAA01";
    private const string SecondId = "trackBBBB02";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}";

    private static MainWindow Window(string? active, params Profile[] profiles)
    {
        var main = new MainWindow();
        main.ReplaceSettingsForTests(new AppSettings { ActiveProfileName = active, Profiles = [.. profiles] });
        return main;
    }

    private static T Named<T>(MainWindow main, string name) where T : class => (T)main.FindName(name);

    // In a window that never loads, IsOpen reads false; what the window asked for is the local value.
    private static bool Asked(Popup popup) => popup.ReadLocalValue(Popup.IsOpenProperty) is true;

    [Fact]
    public void The_button_names_the_active_profile() => StaTestThread.Invoke(() =>
    {
        var profile = new Profile { Name = "Lo-fi mixes", Url = Watch(FirstId) };
        var main = Window(null, profile);
        var button = Named<Button>(main, "ProfilesButton");
        var text = Named<TextBlock>(main, "ProfilesButtonText");
        var rail = Named<FrameworkElement>(main, "ProfilesButtonRail");

        Assert.Equal("Profiles", text.Text);
        Assert.Equal("Profiles. None active", AutomationProperties.GetName(button));
        Assert.Equal(Visibility.Collapsed, rail.Visibility);

        main.OpenProfile(profile);

        Assert.Equal("Lo-fi mixes", text.Text);
        Assert.Equal("Lo-fi mixes", button.ToolTip);
        Assert.Equal("Profiles. Active: Lo-fi mixes", AutomationProperties.GetName(button));
        Assert.Equal(Visibility.Visible, rail.Visibility);

        main.OpenProfile(null);
        Assert.Equal("Profiles", text.Text);
    });

    [Theory]
    [InlineData("sharp-dark", "theme", true)]
    [InlineData("minimal", "theme", true)]
    [InlineData("soft-glass", "theme", true)]
    [InlineData("soft-glass", "square", false)]
    public void The_buttons_rail_is_a_bar_with_capped_ends_and_never_a_lens(string themeId, string corners, bool capped) =>
        StaTestThread.Invoke(() =>
        {
            try
            {
                ThemeResourceApplier.Apply(Application.Current.Resources,
                    new ThemeSettings { ThemeId = themeId, CornerStyle = corners });
                var main = Window("Lo-fi mixes", new Profile { Name = "Lo-fi mixes", Url = Watch(FirstId) });
                ThemeResourceApplier.Apply(Application.Current.Resources,
                    new ThemeSettings { ThemeId = themeId, CornerStyle = corners });
                var button = Named<Button>(main, "ProfilesButton");
                button.Measure(new Size(204, 52));
                button.Arrange(new Rect(0, 0, 204, 52));
                var rail = Named<FrameworkElement>(main, "ProfilesButtonRail");
                bool Paints(double x, double y) => VisualTreeHelper.HitTest(rail, new Point(x, y)) is not null;

                Assert.Equal((4, 16), (rail.ActualWidth, rail.ActualHeight));
                // Full width as soon as the caps end, 2 DIP in from either end.
                foreach (var y in new[] { 2.5, 8, 13.5 })
                    Assert.True(Paints(0.1, y) && Paints(3.9, y), $"The rail narrows {y} DIP down.");
                Assert.Equal(!capped, Paints(0.1, 0.1));
            }
            finally
            {
                ThemeResourceApplier.Apply(Application.Current.Resources, new ThemeSettings());
            }
        });

    [Theory]
    [InlineData(null)]
    [InlineData(Key.Down)]
    [InlineData(Key.F4)]
    public void The_button_opens_the_panel_on_the_active_profile_and_a_second_click_only_closes_it(Key? key) =>
        StaTestThread.Invoke(() =>
        {
            var main = Window("Second", new Profile { Name = "First", Url = Watch(FirstId) },
                new Profile { Name = "Second", Url = Watch(SecondId) });
            var button = Named<Button>(main, "ProfilesButton");
            var popup = (Popup)main.FindName("ProfilesPopup");
            var panel = (ProfilePanel)main.FindName("ProfilePanel");
            using var source = UiInput.Hidden();

            if (key is { } pressed) Assert.True(UiInput.Press(button, pressed, source));
            else UiInput.Click(button);

            Assert.True(Asked(popup));
            Assert.Null(PresentationSource.FromVisual(panel));   // nothing reached the desktop
            Assert.Equal("Second", ((ListBox)panel.FindName("List")).SelectedItem.ToString());
            Assert.Equal("Open", button.Tag);                    // the accent border
            Assert.False(button.IsHitTestVisible);

            UiInput.Click(button);

            Assert.False(Asked(popup));
            Assert.Null(button.Tag);
            Assert.True(button.IsHitTestVisible);
        });

    [Fact]
    public void Opening_from_the_panel_closes_it_and_opens_the_active_profile_again() => StaTestThread.Invoke(() =>
    {
        var main = Window("First", new Profile { Name = "First", Url = Watch(FirstId) });
        var popup = (Popup)main.FindName("ProfilesPopup");
        var panel = (ProfilePanel)main.FindName("ProfilePanel");
        using var source = UiInput.Hidden();
        UiInput.Click(Named<Button>(main, "ProfilesButton"));

        UiInput.Press(panel, Key.Enter, source);

        Assert.False(Asked(popup));
        Assert.Equal(Watch(FirstId), main.PendingUrlForTests);
    });

    [Fact]
    public void Escape_closes_the_panel_and_a_busy_window_will_not_open_it() => StaTestThread.Invoke(() =>
    {
        var main = Window(null, new Profile { Name = "First", Url = Watch(FirstId) });
        var button = Named<Button>(main, "ProfilesButton");
        var popup = (Popup)main.FindName("ProfilesPopup");
        using var source = UiInput.Hidden();
        UiInput.Click(button);

        UiInput.Press((ProfilePanel)main.FindName("ProfilePanel"), Key.Escape, source);
        Assert.False(Asked(popup));
        Assert.Null(main.PendingUrlForTests);

        UiInput.Click(button);
        main.BeginReturnForTests();
        Assert.False(Asked(popup));                              // a return in flight closes it
        UiInput.Click(button);
        Assert.False(Asked(popup));
    });

    [Fact]
    public void The_star_follows_the_Source_page_and_the_profile_list() => StaTestThread.Invoke(() =>
    {
        var main = Window(null, new Profile { Name = "First", Url = Watch(FirstId) });
        var star = Named<Button>(main, "SaveProfileButton");
        var icon = Named<LineIcon>(main, "SaveProfileIcon");

        void Expect(bool enabled, bool filled, string says)
        {
            Assert.Equal(enabled, star.IsEnabled);
            Assert.Equal(filled, icon.IsFilled);
            Assert.Equal(says, star.ToolTip);
        }

        main.SourceAddressChangedForTests(Watch(FirstId));
        Expect(true, true, "Saved. Edit this profile");
        Assert.Equal("Saved. Edit this profile", AutomationProperties.GetName(star));

        main.SourceAddressChangedForTests(Watch(SecondId));
        Expect(true, false, "Save as profile");
        Assert.Equal("Save as profile", AutomationProperties.GetName(star));

        foreach (var unsavable in new[] { "https://www.youtube.com/", "https://example.com/" })
        {
            main.SourceAddressChangedForTests(unsavable);
            Expect(false, false, "Open a video, playlist or channel to save it");
        }

        main.SourceAddressChangedForTests(Watch(SecondId));
        main.ReplaceSettingsForTests(new AppSettings
        {
            LastUrl = Watch(SecondId),
            Profiles = { new Profile { Name = "Second", Url = Watch(SecondId) } },
        });
        Expect(true, true, "Saved. Edit this profile");
    });

    [Fact]
    public void The_star_follows_the_Popout_while_one_is_open() => StaTestThread.Invoke(() =>
    {
        var main = Window(null, new Profile { Name = "Second", Url = Watch(SecondId) });
        var icon = Named<LineIcon>(main, "SaveProfileIcon");
        main.SourceAddressChangedForTests("https://www.youtube.com/");
        var player = new PlayerWindow(null!, Watch(FirstId), false, null, 960, 540);

        main.HostPlayerForTests(player);
        Assert.True(Named<Button>(main, "SaveProfileButton").IsEnabled);
        Assert.False(icon.IsFilled);

        Assert.True(player.TryRetargetForNewWindow(Watch(SecondId)));
        Assert.True(icon.IsFilled);

        main.AttachPlayerForTests(null);
        player.TryRetargetForNewWindow(Watch(FirstId));
        Assert.False(Named<Button>(main, "SaveProfileButton").IsEnabled);   // back on the Source's Home
    });

    [Fact]
    public void The_Popouts_own_star_gives_the_same_answer() => StaTestThread.Invoke(() =>
    {
        var main = Window(null, new Profile { Name = "First", Url = Watch(FirstId) });
        var player = new PlayerWindow(null!, Watch(FirstId), false, null, 960, 540);
        var star = (Button)player.FindName("SaveProfileButton");
        void Says(string expected)
        {
            Assert.Equal(expected, AutomationProperties.GetName(star));
            Assert.Equal(expected, AutomationProperties.GetName(Named<Button>(main, "SaveProfileButton")));
        }

        main.HostPlayerForTests(player);
        Says("Saved. Edit this profile");                        // right as it opens

        Assert.True(player.TryRetargetForNewWindow(Watch(SecondId)));
        Says("Save as profile");

        // Saved, then deleted again, without the page moving.
        main.ReplaceSettingsForTests(new AppSettings { Profiles = { new Profile { Name = "Second", Url = Watch(SecondId) } } });
        Says("Saved. Edit this profile");
        main.ReplaceSettingsForTests(new AppSettings());
        Says("Save as profile");
        player.Close();
    });
}
