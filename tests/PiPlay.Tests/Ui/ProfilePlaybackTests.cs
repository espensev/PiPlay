using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using PiPlay.Models;
using PiPlay.Services;

namespace PiPlay.Tests;

public class ProfilePlaybackTests
{
    private const string FirstId = "trackAAAA01";
    private const string SecondId = "trackBBBB02";
    private const string ListId = "PLreview123";
    private static string Watch(string id) => $"https://www.youtube.com/watch?v={id}&list={ListId}";
    private static (MainWindow Main, PlayerWindow Player) Open(Profile profile)
    {
        var main = new MainWindow();
        var settings = new AppSettings { Profiles = [profile] };
        settings.Player.FocusedPresentation = false;
        main.ReplaceSettingsForTests(settings);
        var player = new PlayerWindow(null!, Watch(FirstId), false, null, 960, 540,
                                      presentation: PopoutPresentation.Focused);
        main.AttachPlayerForTests(player);
        main.ShowSourcePlaceholder(true);
        main.SeedPopoutReturnForTests(FirstId, true, sourcePlaylistId: ListId);
        main.OpenProfile(profile);
        return (main, player);
    }

    [Fact]
    public void Card_should_follow_the_later_Popout_title() => StaTestThread.Invoke(() =>
    {
        var (main, player) = Open(new Profile { Name = "Saved collection", Url = Watch(FirstId) });
        player.TrackReturnIdentity(Watch(SecondId));
        player.SetStageTitle("Second track - YouTube");
        Assert.Equal(SecondId, player.ReturnVideoId);
        Assert.Equal("Second track", ((TextBlock)player.FindName("PopoutTitleText")).Text);
        Assert.Equal("Second track", ((TextBlock)main.FindName("PlaceholderTitleText")).Text);
    });

    [Fact]
    public void Capture_during_profile_navigation_pairs_identity_with_the_sampled_document() => StaTestThread.Invoke(() =>
    {
        var (_, player) = Open(new Profile { Name = "First", Url = Watch(FirstId) });
        var first = new PlayerState(13, false, 100, 0.5, false, 1) { DocumentUrl = Watch(FirstId) };
        player.ApplyReturnPlaybackState(first, Watch(FirstId));
        var second = new PlayerState(73, true, 120, 0.7, false, 1) { DocumentUrl = Watch(SecondId) };
        player.ApplyReturnPlaybackState(second, Watch(FirstId));
        Assert.Equal(FirstId, player.ReturnVideoId);
        Assert.Equal(13, player.ReturnSecondsForTests);
        player.ApplyReturnPlaybackState(second, Watch(SecondId));
        Assert.Equal(SecondId, player.ReturnVideoId);
        Assert.Equal(ListId, player.ReturnPlaylistId);
        Assert.Equal(73, player.ReturnSecondsForTests);
    });

    [Fact]
    public void Ordinary_return_targets_the_new_video_and_playlist() => StaTestThread.Invoke(() =>
    {
        var (main, player) = Open(new Profile { Name = "Saved collection", Url = Watch(FirstId) });
        player.TrackReturnIdentity(Watch(SecondId));
        var state = player.CaptureReturnStateNowAsync().GetAwaiter().GetResult();
        state.LastKnownSeconds = 73;
        state.Paused = true;
        main.ApplyReturnActionAsync(state).GetAwaiter().GetResult();
        Assert.Equal(ReturnAction.Navigate, main.LastReturnActionForTests);
        Assert.Equal(Watch(SecondId) + "&t=73s", main.PendingUrlForTests);
        Assert.True(main.PendingReturnReplayForTests!.Paused);
    });

    [Fact]
    public void Choosing_a_channel_should_keep_the_Source_available_for_return() => StaTestThread.Invoke(() =>
    {
        var (main, _) = Open(new Profile { Name = "Channel", Url = "https://www.youtube.com/@review" });
        main.ApplyReturnActionAsync(new PlayerReturnState { VideoId = FirstId, PlaylistId = ListId, LastKnownSeconds = 25, Paused = false }).GetAwaiter().GetResult();
        Assert.Null(main.PendingUrlForTests);
        Assert.Equal(ReturnAction.SeekAndPlay, main.LastReturnActionForTests);
        Assert.Contains("Bring the video back before opening a browse-only profile.",
            ((TextBlock)main.FindName("PlaceholderNoteText")).Text);
    });

    [Fact]
    public void Retarget_should_use_the_global_presentation_when_unset() => StaTestThread.Invoke(() =>
    {
        var (_, player) = Open(new Profile { Name = "Default", Url = Watch(SecondId) });
        Assert.Equal(PopoutPresentation.Standard, player.PresentationForTests);
    });

    [Fact]
    public void Retarget_without_profile_bounds_keeps_the_popout_where_the_user_put_it() => StaTestThread.Invoke(() =>
    {
        var profile = new Profile { Name = "No bounds", Url = Watch(SecondId) };
        var main = new MainWindow();
        var settings = new AppSettings { Profiles = [profile] };
        settings.Player.FocusedPresentation = false;
        settings.Player.Placement = new PlacementData { X = 444, Y = 333, Width = 960, Height = 540 };
        main.ReplaceSettingsForTests(settings);
        var player = new PlayerWindow(null!, Watch(FirstId), false, null, 960, 540,
                                      presentation: PopoutPresentation.Focused);
        main.AttachPlayerForTests(player);
        main.ShowSourcePlaceholder(true);
        main.SeedPopoutReturnForTests(FirstId, true, sourcePlaylistId: ListId);
        _ = new WindowInteropHelper(player).EnsureHandle();
        var before = WindowPlacementService.TryCapture(player);

        main.OpenProfile(profile);

        var after = WindowPlacementService.TryCapture(player);
        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.Equal((before!.X, before.Y), (after!.X, after.Y));
    });

    [Fact]
    public void Edited_profile_address_navigates_the_Source_like_selecting_the_profile() => StaTestThread.Invoke(() =>
    {
        var main = new MainWindow(new AppSettings
        {
            Profiles = { new Profile { Name = "P", Url = Watch(FirstId) } },
        });

        main.ApplyEditedProfileAddress(Watch(SecondId));

        Assert.Equal(Watch(SecondId), main.PendingUrlForTests);
    });

    [Fact]
    public void Playlist_only_retarget_should_start_a_watch_item() => StaTestThread.Invoke(() =>
    {
        var (_, player) = Open(new Profile { Name = "Playlist", Url = $"https://www.youtube.com/playlist?list={ListId}" });
        var destination = player.CurrentLiveUrl;
        Assert.Equal("/playlist", new Uri(destination).AbsolutePath);
        player.StartRetargetedPlaylistAsync(() => destination, () => Task.FromResult<string?>(Watch(SecondId)))
            .GetAwaiter().GetResult();
        Assert.Equal(Watch(SecondId), player.CurrentLiveUrl);
    });

    [Fact]
    public void Edited_schemeless_channel_should_open_the_validated_channel()
    {
        const string typed = "youtube.com/@review";
        Assert.True(YouTubeUrlHelper.IsSupportedProfileUrl(typed, out var expected));
        Assert.Equal(expected, MainWindow.ResolveNavigationUrl(typed));
    }

    [Fact]
    public void Superseded_profile_and_failed_navigation_cannot_launch() => StaTestThread.Invoke(() =>
    {
        var first = new Profile { Name = "First", Url = Watch(FirstId) };
        var second = new Profile { Name = "Second", Url = Watch(SecondId) };
        var main = new MainWindow();
        main.ReplaceSettingsForTests(new AppSettings { Profiles = [first, second] });
        var launches = new List<string?>();
        Task<bool> Complete(ulong id, bool success, string url) => main.CompleteProfileNavigationAsync(
            id, success, () => url, _ => Task.FromResult(true), target =>
            {
                launches.Add(target.VideoId);
                return Task.CompletedTask;
            });

        main.OpenProfile(first);
        main.ObserveProfileNavigation(1, first.Url);
        main.OpenProfile(second);
        main.ObserveProfileNavigation(2, second.Url);
        Assert.False(Complete(1, false, first.Url).GetAwaiter().GetResult());
        Assert.True(Complete(2, true, second.Url).GetAwaiter().GetResult());
        Assert.Equal([SecondId], launches);
        main.OpenProfile(first);
        main.ObserveProfileNavigation(3, first.Url);
        Assert.True(Complete(3, false, first.Url).GetAwaiter().GetResult());
        Assert.Single(launches);
    });

    [Fact]
    public void A_profile_whose_video_does_not_come_says_so_until_the_page_changes() => StaTestThread.Invoke(() =>
    {
        var profile = new Profile { Name = "First", Url = Watch(FirstId) };
        var main = new MainWindow();
        main.ReplaceSettingsForTests(new AppSettings { Profiles = [profile] });
        main.SetBrowserReadyForTests(true);
        var notice = (Border)main.FindName("SourceNotice");
        ulong id = 0;
        bool Says(bool loaded = true, Action? meanwhile = null)
        {
            main.OpenProfile(profile);
            main.ObserveProfileNavigation(++id, profile.Url);
            Assert.True(main.CompleteProfileNavigationAsync(id, loaded, () => profile.Url,
                _ =>
                {
                    meanwhile?.Invoke();
                    return Task.FromResult(false);
                },
                _ => throw new InvalidOperationException("There was no video.")).GetAwaiter().GetResult());
            return notice.Visibility == Visibility.Visible;
        }

        Assert.False(Says(loaded: false));                                    // the page says it itself
        Assert.False(Says(meanwhile: () => main.OpenProfile(null)));          // no longer wanted
        foreach (var end in new Action[]
                 {
                     () => UiInput.Click((Button)main.FindName("SourceNoticeCloseButton")),
                     () => main.SourceAddressChangedForTests(Watch(SecondId)),
                     () => main.NavigateTo("https://www.youtube.com/"),
                     () => main.ShowSourcePlaceholder(true),
                 })
        {
            Assert.True(Says());
            Assert.Equal(MainWindow.ProfileDidNotPopOut, ((TextBlock)main.FindName("SourceNoticeText")).Text);
            end();
            Assert.Equal(Visibility.Collapsed, notice.Visibility);
        }
        main.ShowSourcePlaceholder(false);
        Assert.False(Says(meanwhile: () => main.BeginPopoutLaunchForTests()));   // it is popping out already
    });

    [Fact]
    public void Short_share_link_should_keep_the_same_mix_parameters_as_watch()
    {
        const string query = "list=RDtrackAAAA01&index=4&start_radio=1";
        Assert.True(YouTubeUrlHelper.IsSupportedProfileUrl($"https://youtu.be/{FirstId}?{query}", out var normalized));
        Assert.Equal($"https://www.youtube.com/watch?v={FirstId}&{query}", normalized);
    }

    [Fact]
    public void Auto_can_be_switched_off_from_the_open_placeholder() => StaTestThread.Invoke(() =>
    {
        var main = new MainWindow();
        var auto = (ToggleButton)main.FindName("AutoToggle");
        auto.IsChecked = true;
        main.ShowSourcePlaceholder(true);
        Assert.True(auto.IsEnabled, "Auto is on and the Source card is visible, but the control is disabled.");
    });
}
