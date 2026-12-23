using System.IO;
using System.Windows;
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

    [Theory]
    [InlineData(MessageBoxResult.Cancel)]
    [InlineData(MessageBoxResult.Continue)]
    [InlineData(MessageBoxResult.TryAgain)]
    public void PiPlay_starts_as_the_answer_to_its_question_says(MessageBoxResult answer) => StaTestThread.Invoke(() =>
    {
        var before = Seed();
        var held = new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var asked = 0;

        var window = App.CreateMainWindow(new SettingsService { StartPatience = TimeSpan.Zero }, [], () =>
        {
            asked++;
            if (answer == MessageBoxResult.TryAgain) held.Dispose();
            return answer;
        });

        held.Dispose();
        Assert.Equal(1, asked);
        Assert.Equal(answer == MessageBoxResult.Cancel, window is null);
        if (window is not null)
            Assert.Equal(answer == MessageBoxResult.TryAgain, ((ToggleButton)window.FindName("AutoToggle")).IsChecked);
        window?.Close();
        if (answer != MessageBoxResult.TryAgain) Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    });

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

        Assert.Equal([SettingsService.NotSavedOverAnother], said);
        Assert.Equal(restored, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("{}")]
    public void A_rejected_profile_deletion_is_not_recovered_on_restart(string? interrupted) => StaTestThread.Invoke(() =>
    {
        Seed();
        if (interrupted != null) File.WriteAllText(AppPaths.SettingsFile + ".tmp", interrupted);
        var settings = new SettingsService().Load();
        var window = new MainWindow(settings);
        try
        {
            using (new FileStream(AppPaths.SettingsFile, FileMode.Create, FileAccess.Write, FileShare.Read))
                Assert.False(window.DeleteProfile(Assert.Single(settings.Profiles)));
            // Simulate interruption before the window can save on close.
            Assert.Equal("Saved", Assert.Single(new SettingsService().Load().Profiles).Name);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void A_missing_start_warns_once_even_if_the_new_file_stays_locked_until_removed() =>
        StaTestThread.Invoke(() =>
    {
        Seed();
        File.Delete(AppPaths.SettingsFile);
        var window = new MainWindow(new SettingsService().Load());
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        try
        {
            using (new FileStream(AppPaths.SettingsFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Press(window, "PinToggle");
                Press(window, "AutoToggle");
                Assert.Equal([SettingsService.NotSavedThisSession], said);
            }
            File.Delete(AppPaths.SettingsFile);
            Press(window, "PinToggle");
            Assert.Single(said);
        }
        finally { window.Close(); }
        Assert.False(File.Exists(AppPaths.SettingsFile));
    });

    [Fact]
    public void A_session_that_began_without_a_file_reports_new_versions_but_never_writes_defaults() =>
        StaTestThread.Invoke(() =>
    {
        Seed();
        File.Delete(AppPaths.SettingsFile);
        var window = new MainWindow(new SettingsService().Load());
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        try
        {
            foreach (var text in new[] { "{}", "{ }", "{ }" })
            {
                File.WriteAllText(AppPaths.SettingsFile, text);
                Press(window, "PinToggle");
                Assert.Equal(text, File.ReadAllText(AppPaths.SettingsFile));
            }
            File.Delete(AppPaths.SettingsFile);
            Press(window, "PinToggle");
            Assert.Equal(Enumerable.Repeat(SettingsService.NotSavedThisSession, 2), said);
        }
        finally { window.Close(); }
        Assert.False(File.Exists(AppPaths.SettingsFile));
    });

    [Fact]
    public void Each_version_that_somebody_puts_there_is_told_once() => StaTestThread.Invoke(() =>
    {
        Seed();
        var window = new MainWindow(new SettingsService().Load());
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        try
        {
            foreach (var (name, count) in new[] { ("B", 1), ("C", 2), ("B", 2) })
            {
                var text = $$"""{"schemaVersion":5,"profiles":[{"name":"{{name}}"}]}""";
                File.WriteAllText(AppPaths.SettingsFile, text);
                Press(window, "PinToggle");
                Press(window, "PinToggle");
                Assert.Equal(Enumerable.Repeat(SettingsService.NotSavedOverAnother, count), said);
                Assert.Equal(text, File.ReadAllText(AppPaths.SettingsFile));
            }
            File.Delete(AppPaths.SettingsFile);
            Press(window, "PinToggle");
            Assert.Equal("Saved", Assert.Single(new SettingsService().Load().Profiles).Name);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("Auto")]
    [InlineData("open a profile")]
    [InlineData("open none")]
    [InlineData("close the Popout")]
    public void Whatever_saves_without_a_dialog_says_that_nothing_is_saved(string what) => StaTestThread.Invoke(() =>
    {
        Seed();
        var settings = new SettingsService().Load();
        var window = new MainWindow(settings);
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        var popout = what == "close the Popout" ? new PlayerWindow(null!, Page, false, null, 960, 540) : null;
        if (popout is not null) window.HostPlayerForTests(popout);
        File.AppendAllText(AppPaths.SettingsFile, "\n");   // somebody's edit
        var edited = File.ReadAllBytes(AppPaths.SettingsFile);

        if (what == "Auto") Press(window, "AutoToggle");
        if (what == "open a profile") window.OpenProfile(settings.Profiles[0]);
        if (what == "open none") window.OpenProfile(null);
        popout?.Close();
        window.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);

        Assert.Equal([SettingsService.NotSavedOverAnother], said);
        window.Close();
        Assert.Equal(edited, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Theory]
    [InlineData("emptied")]
    [InlineData("cut off")]
    [InlineData("edited by hand, a comma missing")]
    [InlineData("changed, and deleted once PiPlay had said so")]
    public void The_profiles_survive_whatever_spoils_the_file_while_PiPlay_runs(string how) => StaTestThread.Invoke(() =>
    {
        var whole = System.Text.Encoding.UTF8.GetString(Seed());
        var window = new MainWindow(new SettingsService().Load());
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        var changed = how.StartsWith("changed", StringComparison.Ordinal);
        File.WriteAllText(AppPaths.SettingsFile, how switch
        {
            "emptied" => "",
            "cut off" => whole[..60],
            "edited by hand, a comma missing" => whole.Remove(whole.IndexOf(','), 1),
            _ => whole + "\n",
        });

        Press(window, "PinToggle");
        Assert.Equal(changed ? [SettingsService.NotSavedOverAnother] : [], said);
        if (changed) File.Delete(AppPaths.SettingsFile);
        window.Close();

        var next = new SettingsService().LoadForStart(() => throw new InvalidOperationException("The user was asked."))!;
        Assert.Equal("Saved", Assert.Single(next.Profiles).Name);
        Assert.True(next.MainWindow.Topmost);
    });

    [Fact]
    public void The_profiles_survive_a_file_that_is_emptied_and_still_open_elsewhere_as_PiPlay_closes() => StaTestThread.Invoke(() =>
    {
        Seed();
        var window = new MainWindow(new SettingsService().Load());

        using (new FileStream(AppPaths.SettingsFile, FileMode.Create, FileAccess.Write, FileShare.Read)) window.Close();

        var next = new SettingsService().LoadForStart(() => throw new InvalidOperationException("The user was asked."))!;
        Assert.Equal("Saved", Assert.Single(next.Profiles).Name);
    });

    [Theory]
    [InlineData("adds the text later")]
    [InlineData("exchanges it once more")]
    public void The_defaults_of_a_session_without_a_file_never_get_in_the_way_of_one_that_arrives(string other) =>
        StaTestThread.Invoke(() =>
    {
        const string theirs = "{\"schemaVersion\":5,\"profiles\":[{\"name\":\"Theirs\"}]}";
        File.Delete(AppPaths.SettingsFile);
        var window = new MainWindow(new SettingsService().Load());
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        File.WriteAllText(AppPaths.SettingsFile, other == "adds the text later" ? "" : theirs);
        Press(window, "PinToggle");
        Assert.Equal([SettingsService.NotSavedThisSession], said);

        if (other == "exchanges it once more") File.Delete(AppPaths.SettingsFile);
        window.Close();                                                              // and here PiPlay saves
        if (other == "exchanges it once more") Assert.False(File.Exists(AppPaths.SettingsFile));   // a rename needs the name
        File.AppendAllText(AppPaths.SettingsFile, theirs);

        var next = new SettingsService().LoadForStart(() => throw new InvalidOperationException("The user was asked."))!;
        Assert.Equal("Theirs", Assert.Single(next.Profiles).Name);
    });

    [Theory]
    [InlineData("Pin")]
    [InlineData("a profile change")]
    [InlineData("Done")]
    public void PiPlay_says_it_anew_when_it_happens_anew(string savesInBetween) => StaTestThread.Invoke(() =>
    {
        Seed();
        var settings = new SettingsService().Load();
        var window = new MainWindow(settings);
        var said = new List<string>();
        window.WarnNotSaved = (_, why) => said.Add(why);
        void Change()
        {
            File.AppendAllText(AppPaths.SettingsFile, "\n");
            Press(window, "PinToggle");
        }
        Change();
        Assert.Single(said);

        File.Delete(AppPaths.SettingsFile);
        if (savesInBetween == "Pin") Press(window, "PinToggle");
        if (savesInBetween == "a profile change") Assert.True(window.DeleteProfile(settings.Profiles[0]));
        if (savesInBetween == "Done")
            Assert.True(window.ApplyPlayerPreferences("dark", "#4AAFD5", "normal", false, null, null, null));
        Assert.True(File.Exists(AppPaths.SettingsFile));   // PiPlay saves again
        Change();

        Assert.Equal([SettingsService.NotSavedOverAnother, SettingsService.NotSavedOverAnother], said);
        window.Close();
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

        Assert.Equal([SettingsService.NotSavedOverAnother], said);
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
