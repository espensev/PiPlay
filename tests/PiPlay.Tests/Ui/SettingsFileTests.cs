using System.IO;
using System.Windows.Controls;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>What the main window does in a session that started without the settings file.</summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SettingsFileTests
{
    private const string Page = "https://www.youtube.com/watch?v=trackAAAA01";

    /// <summary>One profile and Auto on, as an earlier session left them.</summary>
    private static byte[] Seed()
    {
        Assert.True(new SettingsService().Save(new AppSettings
        {
            AutoPopout = true,
            Profiles = { new Profile { Name = "Saved", Url = Page } },
        }));
        return File.ReadAllBytes(AppPaths.SettingsFile);
    }

    /// <summary>The settings as App hands them to the window, read while another program has the file.</summary>
    private static AppSettings LoadHeld()
    {
        using var held = new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None);
        return new SettingsService().Load();
    }

    [Fact]
    public void Closing_PiPlay_leaves_a_file_it_could_not_read_as_it_was() => StaTestThread.Invoke(() =>
    {
        var before = Seed();
        var window = new MainWindow(LoadHeld());

        window.Close();

        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Fact]
    public void After_a_session_without_the_file_the_next_one_has_the_profiles_and_Auto() => StaTestThread.Invoke(() =>
    {
        Seed();
        new MainWindow(LoadHeld()).Close();

        var settings = new SettingsService().Load();
        var next = new MainWindow(settings);
        next.OpenProfile(Assert.Single(settings.Profiles));
        next.Close();

        var left = new SettingsService().Load();
        Assert.Equal("Saved", Assert.Single(left.Profiles).Name);
        Assert.Equal("Saved", left.ActiveProfileName);
        Assert.True(left.AutoPopout);
    });

    [Fact]
    public void Closing_PiPlay_leaves_a_file_that_was_put_back_meanwhile() => StaTestThread.Invoke(() =>
    {
        File.Delete(AppPaths.SettingsFile);
        var window = new MainWindow();
        var restored = Seed();

        window.Close();

        Assert.Equal(restored, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_a_reset_the_Settings_button_works_again(bool written) => StaTestThread.Invoke(() =>
    {
        Seed();
        var window = new MainWindow();
        var said = new List<string>();

        using (written ? null : new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
            window.PerformResetAppState((_, text) => said.Add(text));

        Assert.Equal([written ? PrivacyService.ResetDoneBody : PrivacyService.ResetFailed], said);
        Assert.True(((Button)window.FindName("SettingsButton")).IsEnabled);
        window.Close();
    });

    [Fact]
    public void Without_the_file_a_profile_is_not_saved_and_PiPlay_says_why() => StaTestThread.Invoke(() =>
    {
        var before = Seed();
        var window = new MainWindow(LoadHeld());
        window.SetLastUrlForTests(Page);
        window.AskSaveProfile = (_, _) => new SaveProfileChoice(false, "New", null, false, false);
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);

        UiInput.Click((Button)window.FindName("SaveProfileButton"));

        Assert.Equal([SettingsService.NotSavedThisSession], said);
        Assert.Equal("Profiles", ((TextBlock)window.FindName("ProfilesButtonText")).Text);
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
        window.Close();
    });

    [Fact]
    public void A_reset_that_cannot_be_written_keeps_the_profiles() => StaTestThread.Invoke(() =>
    {
        Seed();
        var window = new MainWindow();

        using (new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(window.ApplyResetState());
        window.Close();

        Assert.Equal("Saved", Assert.Single(new SettingsService().Load().Profiles).Name);
    });
}
