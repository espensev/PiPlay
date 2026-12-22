using System.IO;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

/// <summary>What the main window does when the settings file cannot be read or written, or has changed.</summary>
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
        window.WarnNotSaved = (_, _) => Assert.Fail("The question at the start said it.");

        Press(window, "PinToggle");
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

    /// <summary>The Pin or the Auto button, pressed. Then PiPlay gets idle.</summary>
    private static void Press(MainWindow window, string toggle)
    {
        var button = (ToggleButton)window.FindName(toggle);
        button.IsChecked = button.IsChecked != true;
        window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_that_was_put_back_meanwhile_stays_and_PiPlay_says_so_once(bool fileAtStart) =>
        StaTestThread.Invoke(() =>
    {
        File.Delete(AppPaths.SettingsFile);
        if (fileAtStart) Assert.True(new SettingsService().Save(new AppSettings()));
        var window = new MainWindow();
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        Press(window, "PinToggle");                // PiPlay's own save
        Assert.True(new SettingsService().Load().MainWindow.Topmost);
        var restored = Seed();

        Press(window, "PinToggle");
        Press(window, "AutoToggle");
        window.Close();

        Assert.Equal([SettingsService.NotSavedThisSession], said);
        Assert.Equal(restored, File.ReadAllBytes(AppPaths.SettingsFile));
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
    [InlineData("a write that failed")]
    [InlineData("a session without the file, until a reset")]
    public void An_earlier_message_does_not_hide_that_nothing_is_saved_any_more(string earlier) => StaTestThread.Invoke(() =>
    {
        Seed();
        var failed = earlier == "a write that failed";
        var window = new MainWindow(failed ? new SettingsService().Load() : LoadHeld());
        window.SetLastUrlForTests("https://www.youtube.com/watch?v=trackBBBB02");
        window.AskSaveProfile = (_, _) => new SaveProfileChoice(false, "New", null, false, false);
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        using (failed ? new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None) : null)
            UiInput.Click((Button)window.FindName("SaveProfileButton"));
        Assert.Equal([failed ? SettingsService.NotWritten : SettingsService.NotSavedThisSession], said);
        if (!failed) Assert.True(window.ApplyResetState());
        Press(window, "PinToggle");
        Assert.True(new SettingsService().Load().MainWindow.Topmost);   // PiPlay saves again
        said.Clear();
        Seed();                                                         // and then the file changes

        Press(window, "PinToggle");

        Assert.Equal([SettingsService.NotSavedThisSession], said);
        window.Close();
    });

    [Fact]
    public void A_write_that_fails_is_made_good_on_close_and_not_talked_about() => StaTestThread.Invoke(() =>
    {
        Seed();
        var window = new MainWindow();
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);

        using (new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Press(window, "PinToggle");
        window.Close();

        Assert.Empty(said);
        Assert.True(new SettingsService().Load().MainWindow.Topmost);
    });

    [Theory]
    [InlineData("profile")]
    [InlineData("done")]
    [InlineData("close")]
    public void What_counts_waits_for_the_file_even_after_a_failed_write(string action) => StaTestThread.Invoke(() =>
    {
        Seed();
        var settings = new SettingsService().Load();
        var window = new MainWindow(settings);
        using var held = new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None);
        Press(window, "PinToggle");                // waited, and failed

        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (action == "profile") Assert.False(window.DeleteProfile(settings.Profiles[0]));
        if (action == "done")
            Assert.False(window.ApplyPlayerPreferences("dark", "#4AAFD5", "normal", false, null, null, null));
        if (action == "close") window.Close();

        Assert.InRange(clock.ElapsedMilliseconds, 400, 60_000);
        window.Close();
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
