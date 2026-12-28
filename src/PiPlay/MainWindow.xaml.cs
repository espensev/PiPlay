using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay;

/// <summary>
/// MainWindow / Source Window (spec 12.1). Hosts the YouTube browsing WebView, applies the
/// navigation allowlist, starts the Video Popout lifecycle, shows/hides the Source
/// Placeholder, and coordinates return.
/// </summary>
/// <summary>
/// Source header collapse tiers. Each tier is strictly narrower than the one before; the
/// tier is chosen from what the header's fixed columns actually need at the current density and
/// channel, never from fixed window-width breakpoints.
/// </summary>
internal enum SourceToolbarTier
{
    /// <summary>Brand + channel tag, full profile button width, primary button keeps its text label.</summary>
    Full = 0,
    /// <summary>Primary label hidden (icon only) and the profile button narrows.</summary>
    Compact = 1,
    /// <summary>Brand title text, channel tag and the pinned hint hidden; the icon remains.</summary>
    Narrow = 2,
    /// <summary>Whole brand column hidden, the profile button narrows further and the stage buttons close up.</summary>
    Tight = 3,
}

public partial class MainWindow : Window
{
    // Segoe MDL2 caption glyphs (kept as escapes so the source stays plain ASCII).
    private const string GlyphMaximize = "\uE922";
    private const string GlyphRestore = "\uE923";
    private const string GlyphPopOut = "\uE8A7";
    private const string GlyphBringBack = "\uE73F";
    private const double ProfilesFullWidth = 204;
    private const double ProfilesCompactWidth = 164;
    private const double ProfilesTightWidth = 132;

    private readonly SettingsService _settingsService = new();
    private AppSettings _settings;
    // Remember only fingerprints while saves are blocked, never copies of every settings file.
    private readonly HashSet<string> _reportedVersions = [];
    private readonly HashSet<string> _queuedWarnings = [];
    // Header tier state: the channel tag only exists while a non-default channel is showing, and the
    // currently applied tier decides whether it (and the brand) are visible.
    private bool _channelTitled;
    private SourceToolbarTier _toolbarTier = SourceToolbarTier.Full;
    internal SourceToolbarTier ToolbarTierForTests => _toolbarTier;
    // Whether the Source window is pinned. The header's hint for it only shows while the tier has
    // room for it (see UpdatePinnedHint).
    private bool _sourcePinned;

    private bool _browserReady;
    // Recovery after a browser-process exit (spec 15.4): the environment and Browser control are
    // dead, so the next initialization must recreate both, and handlers wire once per core.
    private bool _browserRebuildRequired;
    private CoreWebView2? _wiredSourceCore;
    // The page Retry returns to after a WebView2 process failure (spec 15.4), or null for the last
    // saved address. Cleared as soon as an initialization consumes it.
    private string? _retrySourceUrl;
    // The address the Source reported last. The address box is no record of it: people type there, and
    // it stays empty on Home and while the Popout has the video.
    private string? _sourceAddress;
    private long _sourceAddressSince;   // on Music, since this address and player ID were seen together
    private string? _musicPlayer, _musicAliasAtLaunch;
    // What the box holds when nothing in it waits to be sent. Any other text was typed there since.
    private string _settledBoxText = string.Empty;
    private bool _deactivated;
    private bool _placementRestored;
    // The profile that already holds the open page, which the star edits instead of saving again.
    private Profile? _savedProfile;
    private bool _savingProfile;
    private string? _pendingUrl;
    private YouTubeTarget? _pendingProfileTarget;
    private ulong? _profileNavigationId;

    // Video Popout lifecycle state (spec 13).
    private bool _popoutInProgress;
    private bool _returnInProgress;
    private PlayerWindow? _player;
    // Where the open Popout's pin and place came from, and go back to when it closes or changes hands
    // (spec 17).
    private PopoutOrigin _popoutOrigin;
    private bool _sourcePinSuspendedForPopout;
    private bool _sourceTopmostBeforePopout;
    private bool _sourceNavigationSuspended;
    private bool _sourceWasPlayingAtPopout;
    // The source's pre-suppression playback settings, captured at popout launch. Used as the return
    // fallback when the popout never reported live state (e.g. X-close before the first sync sample),
    // so suppression's mute is always undone and the source never returns silent (Q-1).
    private double? _sourceVolumeAtPopout;
    private bool? _sourceMutedAtPopout;
    private double? _sourcePlaybackRateAtPopout;
    // The video the source was on when the popout launched: compared against the
    // popout's returned video id to decide navigate-vs-seek on close (spec 14).
    private string? _popoutSourceVideoId;
    // The list the source was in at launch (null = none). A same-video return into a different list
    // (e.g. a Mix started in the popout) must navigate, not seek (spec 14).
    private string? _popoutSourcePlaylistId;
    private int? _popoutSourcePlaylistIndex;
    // True when the popout launched from a playlist page (spec 13.1): even when the launch
    // resolved the page's first item to start, that id is the popout's, not the Source's — any
    // video the popout then reports is somewhere the source is not, so return must navigate.
    private bool _popoutLaunchedWithoutVideo;
    private System.Windows.Threading.DispatcherTimer? _sourceSuppressionTimer;
    private bool _sourceSuppressionTickInProgress;
    private PlayerReturnState? _pendingReturnReplay;
    private PlayerReturnState? _awaitedReturn;   // the one whose page has begun
    private bool _pendingReturnReplayInProgress;

    // Auto (spec §6.1): source-side playback detector + the de-dup key that blocks the return-resume
    // re-pop loop. The timer only runs while Auto is on and the browser is ready.
    private System.Windows.Threading.DispatcherTimer? _autoTimer;
    private bool _autoTickInProgress;
    private string? _autoLastHandledVideoId;
    // A failed Auto suppression attempt must not become a successful handled-video latch, but it
    // also must not reopen a prompt every 250 ms. Block only that failed video until Source moves;
    // manual Pop out remains available and clears the block on success.
    private string? _autoSuppressionFailedVideoId;

    // Color-wheel mouse moves and intensity-slider drags both arrive much faster than WPF can present a
    // frame. Keep only the latest requested (accent, intensity) PAIR and apply it at most once per ~33 ms
    // preview frame — one coalescing channel, because both feed the same accent derivation.
    private readonly System.Windows.Threading.DispatcherTimer _accentPreviewTimer;
    private string? _pendingAccentPreview;
    private int? _pendingAccentIntensityPreview;
    private string? _lastAppliedAccentPreview;
    private int? _lastAppliedAccentIntensityPreview;

    /// <summary>
    /// The accent intensity being previewed while Settings is open, or null to follow the persisted
    /// value. Deliberately VISUAL-ONLY and never written to <c>_settings</c>: the dismiss-without-apply
    /// path reverts by clearing this and re-reading persisted state, so a preview that mutated settings
    /// would make cancel un-revertable.
    /// </summary>
    private int? _previewAccentIntensity;

    // Shutdown owns the final settings save. A PlayerWindow close raised from this path still
    // contributes its placement/state, but must not drive the Source WebView or save a second time.
    private bool _mainWindowClosing;

    // Guards both privacy actions against re-entrancy (double-click, reopen mid-clear).
    private bool _privacyActionInProgress;
    private readonly BrowserDataClearCoordinator _browserDataClearCoordinator = new();
    // True only while Clear browser data is running, so the popout's return handler does not
    // drive source playback against a session that is being wiped.
    private bool _clearingBrowserData;
    // One shared Settings surface can be requested from either window. Keep the instance so a second
    // request activates it instead of opening a competing modal dialog with a different owner.
    private SettingsWindow? _settingsDialog;
    // Full preset preview companion to _previewAccentIntensity. Accent-only preview must derive against
    // the pending preset, not snap back to the persisted one while Settings is open.
    private string? _previewThemeId;

    public MainWindow() : this(initialSettings: null)
    {
    }

    internal MainWindow(AppSettings? initialSettings)
    {
        InitializeComponent();
        BorderlessWindowHelper.EnableExpandedResizeZones(this);
        Controls.KeyboardPlace.KeepIn(this);

        _settings = initialSettings ?? _settingsService.Load();
        // A saved placement decides where the window starts, so the XAML's CenterScreen start, which
        // follows the display the cursor is on, is switched off (spec 16.4).
        if (_settings.MainWindow.Placement is { Width: > 0, Height: > 0 })
            WindowStartupLocation = WindowStartupLocation.Manual;
        _accentPreviewTimer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _accentPreviewTimer.Tick += AccentPreviewTimer_Tick;
        // Assembly-qualified pack URI (not the short form): resolves against the PiPlay assembly
        // regardless of Application.ResourceAssembly, so it loads in production and under tests.
        Icon = new System.Windows.Media.Imaging.BitmapImage(
            new Uri("pack://application:,,,/PiPlay;component/Assets/piplay.ico"));

        BorderlessWindowHelper.EnableProperMaximize(this);

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        StateChanged += (_, _) => UpdateMaximizeAffordance();
        SourceInitialized += (_, _) =>
        {
            // Theme-driven native corner shape (docs/Theme_Preset_Differences.md): explicit theme/override data,
            // never an opacity side effect. Default mode leaves the window DWM-pristine.
            ApplyOwnCornerMode();
            if (_placementRestored) return;
            var saved = NormalizeSourcePlacementForRestore(_settings.MainWindow.Placement, MinWidth, MinHeight);
            // Before Restore, which shows the window: FancyZones decides at the first show (spec 16.4).
            if (saved is { Width: > 0, Height: > 0 }) WindowPlacementService.SkipFancyZonesMoveOnOpening(this);
            WindowPlacementService.Restore(this, saved);
            _placementRestored = true;
        };

        ApplyTopmost(_settings.MainWindow.Topmost);
        ApplyAuto(_settings.AutoPopout);
        ApplySourceAppearance();
        ApplySourceBarOpacity();
        WireProfilePanel();
        RefreshProfiles();
        ApplyChannelTitle();
        Activated += (_, _) => _deactivated = false;
        Deactivated += (_, _) => _deactivated = true;
        ShowAddressInBox();
        UpdatePopoutActionState();
        ApplySourceToolbarLayout(Width);
    }

    private static PlacementData? NormalizeSourcePlacementForRestore(
        PlacementData? placement,
        double minWidthDip,
        double minHeightDip) =>
        placement is null
            ? null
            : PlacementMath.EnsureMinSize(
                placement,
                (int)Math.Ceiling(minWidthDip),
                (int)Math.Ceiling(minHeightDip));

    internal static PlacementData? NormalizeSourcePlacementForRestoreForTests(
        PlacementData? placement,
        double minWidthDip = 760,
        double minHeightDip = 480) =>
        NormalizeSourcePlacementForRestore(placement, minWidthDip, minHeightDip);

    /// <summary>
    /// Surface a non-default channel (e.g. Stable) in the title bar and taskbar so a deployed copy is
    /// differentiable from the dev app at a glance. The Default channel keeps the plain "PiPlay" title.
    /// The header brand always stays "PiPlay"; the long channel title becomes the OS window title and
    /// the brand's tooltip, plus a small "Stable" tag that folds away in the narrow tier.
    /// </summary>
    private void ApplyChannelTitle() => ApplyChannelTitle(AppInfo.Channel);

    internal void ApplyChannelTitleForTests(PiPlayChannel channel) => ApplyChannelTitle(channel);

    private void ApplyChannelTitle(PiPlayChannel channel)
    {
        if (channel == PiPlayChannel.Default)
        {
            _channelTitled = false;
            SourceBrandGroup.ClearValue(FrameworkElement.ToolTipProperty);
            ChannelTag.ClearValue(FrameworkElement.ToolTipProperty);
            ApplySourceToolbarTier(_toolbarTier);
            return;
        }

        var title = AppInfo.FormatTitle(channel, AppInfo.Version, AppInfo.BuildNumber);
        Title = title;
        SourceBrandGroup.ToolTip = title;
        ChannelTag.Text = channel.ToString();
        ChannelTag.ToolTip = title;
        _channelTitled = true;
        ApplySourceToolbarTier(_toolbarTier);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e) => await InitializeBrowserAsync();

    // --- WebView2 initialization + recovery (spec 15, Q-6) ---

    private async Task InitializeBrowserAsync()
    {
        try
        {
            // A browser-process exit killed the environment and the control: recreate both FIRST.
            // The dead control throws from its CoreWebView2 getter, and the command refresh below
            // reads it for the Back button, so any earlier reader would fail every Retry before the
            // rebuild (Retry path; the initial pass never has the flag set).
            if (_browserRebuildRequired) RebuildBrowserControl();

            RuntimeErrorPanel.Visibility = Visibility.Collapsed;
            UpdateSourceCommandAvailability();

            var env = await App.Current.WebViewEnvironment.EnsureCreatedAsync();
            if (_mainWindowClosing) return;

            await Browser.EnsureCoreWebView2Async(env);
            if (_mainWindowClosing)
            {
                // Closing can overtake either WebView await. Do not attach handlers or navigate a
                // browser whose owning window has already entered teardown.
                try { Browser.Dispose(); } catch { /* teardown is already in progress */ }
                return;
            }

            var core = Browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = true;
            core.Settings.IsStatusBarEnabled = false;

            AttachSourceCoreHandlers(core);

            _browserReady = true;
            UpdatePopoutActionState();
            UpdateSourceCommandAvailability();

            // A render-process exit left the core alive: Retry returns to the page the Source was on,
            // recorded when it failed. Never read the core's own Source here: a fresh core reports
            // "about:blank", which as an address is a search for it (RetryAddress, BrowserRecoveryTests).
            var startUrl = _pendingUrl ?? _retrySourceUrl ?? _settings.LastUrl;
            _pendingUrl = null;
            _retrySourceUrl = null;
            NavigateInternal(startUrl, _pendingProfileTarget);
            UpdateAutoDetector();   // start the Auto detector if Auto was left on
            Log.Info("Source browser initialized.");
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            if (_mainWindowClosing) return;
            Log.Error("WebView2 runtime not found.", ex);
            ShowRuntimeError(
                "PiPlay needs the Microsoft Edge WebView2 Evergreen Runtime to display YouTube. " +
                "Install it, then click Retry.",
                isMissingRuntime: true);
        }
        catch (Exception ex)
        {
            if (_mainWindowClosing) return;
            Log.Error("Failed to initialize the Source browser.", ex);
            ShowRuntimeError(
                BrowserFailurePolicy.ExplainStart(ex, AppPaths.WebView2UserDataDir),
                isMissingRuntime: false);
        }
    }

    /// <summary>Subscribe the Source-side core handlers once per core instance: Retry after a
    /// render-process exit reuses the live core and must not double-subscribe.</summary>
    internal void AttachSourceCoreHandlers(CoreWebView2 core)
    {
        if (ReferenceEquals(_wiredSourceCore, core)) return;
        _wiredSourceCore = core;
        core.NavigationStarting += Core_NavigationStarting;
        core.ContentLoading += Core_ContentLoading;
        core.NavigationCompleted += Core_NavigationCompleted;
        core.NewWindowRequested += Core_NewWindowRequested;
        core.SourceChanged += Core_SourceChanged;
        core.HistoryChanged += (_, _) => UpdateSourceCommandAvailability();
        core.ProcessFailed += (_, e) => HandleBrowserProcessFailed(e.ProcessFailedKind);
    }

    /// <summary>
    /// Replace the dead WebView2 control with a fresh one in the same grid slot, wearing the same
    /// style (and therefore the same margins and the Maximized full-bleed trigger). Only called
    /// after a browser-process exit, which kills every CoreWebView2 on the shared environment.
    /// </summary>
    private void RebuildBrowserControl()
    {
        _browserRebuildRequired = false;
        _wiredSourceCore = null;
        _browserReady = false;

        var dead = Browser;
        var parent = (System.Windows.Controls.Panel)dead.Parent;
        var index = parent.Children.IndexOf(dead);
        var replacement = new WebView2 { Style = dead.Style };
        parent.Children.Insert(index, replacement);
        parent.Children.Remove(dead);
        UnregisterName("Browser");
        replacement.Name = "Browser";
        RegisterName("Browser", replacement);
        Browser = replacement;
        try { dead.Dispose(); } catch { /* teardown is already in progress */ }
        Log.Info("Source browser control rebuilt after a browser process failure.");
    }

    /// <summary>
    /// A WebView2 process failure AFTER startup (spec 15.4). Only page-gone kinds reach the user
    /// (BrowserFailurePolicy); WebView2 recovers the rest itself and they are logged only. A
    /// browser-process exit additionally kills the shared environment and the open Popout.
    /// </summary>
    private void HandleBrowserProcessFailed(CoreWebView2ProcessFailedKind kind)
    {
        if (_mainWindowClosing) return;
        Log.Error($"WebView2 process failed ({kind}).");
        if (!BrowserFailurePolicy.IsPageGone(kind)) return;

        var rebuild = BrowserFailurePolicy.RequiresBrowserRebuild(kind);

        // Retry returns to the page the Source was on when it failed. After a render-process exit
        // the core is alive and still reports it; after a browser-process exit the core is dead,
        // and what it reported last is the only record.
        _retrySourceUrl = RetryAddress(rebuild ? _sourceAddress : Browser.CoreWebView2?.Source);

        if (rebuild)
        {
            InvalidateSharedWebViewEnvironment();
            _browserRebuildRequired = true;
            // The Popout's core is dead too. Close it through the normal path: Player_OnClosed's
            // try/catch contains the return scripting against the dead core (worst case it logs
            // and restores the Source chrome, which ShowRuntimeError then re-disables below).
            try { _player?.Close(); } catch { /* already tearing down */ }
        }

        ShowRuntimeError(
            "PiPlay's browser component stopped unexpectedly.\n\nClick Retry to restart it, or close and reopen PiPlay.",
            isMissingRuntime: false,
            title: "The browser stopped");
    }

    /// <summary>
    /// The address Retry can return to, taken from what the browser side has on record. Only a real
    /// page counts: WebView2 reports "about:blank" for a document that is not one.
    /// </summary>
    internal static string? RetryAddress(string? candidate) =>
        candidate is not null && Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? candidate
            : null;

    internal void HandleBrowserProcessFailedForTests(CoreWebView2ProcessFailedKind kind) =>
        HandleBrowserProcessFailed(kind);

    /// <summary>Invalidate the process-wide environment the Source initializes against.</summary>
    private static void InvalidateSharedWebViewEnvironment() =>
        App.SharedWebViewEnvironment.Invalidate();

    internal bool BrowserRebuildPendingForTests => _browserRebuildRequired;
    internal CoreWebView2? WiredSourceCoreForTests => _wiredSourceCore;
    internal string? RetrySourceUrlForTests => _retrySourceUrl;
    internal void RebuildBrowserControlForTests() => RebuildBrowserControl();
    internal Task RetryBrowserForTests() => InitializeBrowserAsync();

    private void ShowRuntimeError(string message, bool isMissingRuntime = true, string? title = null)
    {
        _browserReady = false;
        UpdateAutoDetector();
        if (_pendingReturnReplay is not null || _returnInProgress)
        {
            _pendingReturnReplay = null;
            CompleteReturnTransition();
        }
        RuntimeErrorTitle.Text = title ?? (isMissingRuntime ? "WebView2 Runtime is required" : "The browser did not start");
        DownloadRuntimeButton.Visibility = isMissingRuntime ? Visibility.Visible : Visibility.Collapsed;
        RuntimeErrorText.Text = message;
        RuntimeErrorPanel.Visibility = Visibility.Visible;
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
    }

    private void DownloadRuntime_Click(object sender, RoutedEventArgs e) =>
        ExternalLinks.Open("https://developer.microsoft.com/microsoft-edge/webview2/");

    private async void RetryRuntime_Click(object sender, RoutedEventArgs e) => await InitializeBrowserAsync();

    // --- Navigation policy (spec 15.2) - shared helper, two distinct handlers ---

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        ClearStalePendingReturnReplay(e.Uri);

        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
            NavigationPolicy.IsAllowed(uri))
        {
            if (e.IsRedirected && _profileNavigationId == e.NavigationId && _pendingProfileTarget?.IsPlaylistOnly == true &&
                YouTubeUrlHelper.TryParse(e.Uri, out var redirected) && redirected.PlaylistId == _pendingProfileTarget.PlaylistId)
                _pendingProfileTarget = redirected;
            ObserveProfileNavigation(e.NavigationId, e.Uri);
            return;
        }

        e.Cancel = true;
        Log.Info($"Source navigation blocked, opening externally: {Log.RedactUrl(e.Uri)}");
        SettleAddressBox();   // the page stays, whatever the box asked for
        ExternalLinks.Open(e.Uri);
    }

    /// <summary>
    /// The page of a returned video begins. YouTube can play the video for seconds before the last of its
    /// page has loaded, and what someone picks in that time counts, so the wait begins here.
    /// </summary>
    private void Core_ContentLoading(object? sender, CoreWebView2ContentLoadingEventArgs e)
    {
        _musicPlayer = _musicAliasAtLaunch = null;
        if (TryGetSourceCore() is not { } core) return;
        if (_pendingReturnReplay is not { VideoId: { } video } state || ReferenceEquals(_awaitedReturn, state))
        {
            // A reload replaces the document and its listeners. Keep the same outstanding choices.
            if (_lateSeek is { } waiting && waiting.Matches(core.Source))
                _ = YouTubeDomBridge.ListenOnReloadAsync(core, waiting.Id);
            return;
        }
        if (!IsCurrentSourceReturnReplayTarget(core, state)) return;
        _awaitedReturn = state;
        // YouTube starts the video at the second that the address names. A zero is not named (BuildWatchUrl).
        var isNamed = YouTubeUrlHelper.TryParse(core.Source, out var page) && page.StartSeconds is not null;
        var late = new LateSeek(video, isNamed ? null : state.LastKnownSeconds, state.PlaybackRate, pause: state.Paused == true)
        {
            OpensPage = true,
        };
        BeginLateSeek(late);
        _ = LookAsync(core, late);   // from its first moment on the page notes what someone picks
    }

    private async void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess) ObserveMusicPlayer();
        SettleAddressBox();   // opening the page that is already open reports no new address
        if (await CompleteProfileNavigationAsync(e.NavigationId, e.IsSuccess,
                () => TryGetSourceCore()?.Source, WaitForProfileVideoAsync, target => StartVideoPopoutAsync(target)))
            return;

        if (_pendingReturnReplay is null) return;
        if (!e.IsSuccess)
        {
            var missed = _pendingReturnReplay.LastKnownSeconds;
            _pendingReturnReplay = null;
            CompleteReturnTransition();
            Log.Warn("Returned-video navigation failed; the Source Window is available without replaying state.");
            SayNotAsInThePopout(missed);
            return;
        }

        await ReplayPendingReturnStateAsync();
    }

    internal async Task<bool> CompleteProfileNavigationAsync(ulong navigationId, bool succeeded,
        Func<string?> source, Func<Func<bool>, Task<bool>> waitForVideo, Func<YouTubeTarget, Task> launch)
    {
        if (_pendingProfileTarget is not { } target || _profileNavigationId != navigationId) return false;
        bool OwnsRequest() => ReferenceEquals(target, _pendingProfileTarget) && _profileNavigationId == navigationId;
        bool Current() => OwnsRequest() && IsSourceWindowCurrent &&
            PopoutTargetResolver.MatchesAddress(target, source());
        try
        {
            if (succeeded && Current() && (target.IsPlaylistOnly || await waitForVideo(Current)) && Current())
                await launch(target);
            else if (succeeded && Current() && CanStartVideoPopout)
            {
                Log.Warn("Profile video did not become ready. Pop out video remains available.");
                ShowSourceNotice(ProfileDidNotPopOut);
            }
        }
        finally
        {
            if (OwnsRequest()) _pendingProfileTarget = null;
        }
        return true;
    }

    private async Task<bool> WaitForProfileVideoAsync(Func<bool> current)
    {
        // NavigationCompleted can precede YouTube mounting its media element, by seconds on a slow line.
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < ProfileVideoPatience && current() && CanStartVideoPopout;)
        {
            if (TryGetSourceCore() is not { } core) return false;
            if (await ReadSourceStateAsync(core) is not null) return true;
            await Task.Delay(150);
        }
        return false;
    }

    private static readonly TimeSpan ProfileVideoPatience = TimeSpan.FromSeconds(5);
    internal const string ProfileDidNotPopOut =
        "The profile did not pop out, because PiPlay found no video on its page. When one plays, press Pop out video.";

    /// <summary>One line above the page about something PiPlay did not do. It goes when the page does.</summary>
    internal void ShowSourceNotice(string text)
    {
        SourceNotice.Visibility = Visibility.Visible;
        Prompt.ShowLive(SourceNoticeText, text);
    }

    /// <summary>The video came back, but not as it was.</summary>
    private void SayNotAsInThePopout(int? seconds, double? rate = null) =>
        ShowSourceNotice(NotAsInThePopout(seconds, rate));

    internal static string NotAsInThePopout(int? seconds, double? rate) => (seconds, rate) switch
    {
        // A live stream counts from its own start, which can be months ago. That says nothing to anyone.
        ({ } s and < 24 * 3600, _) => $"PiPlay couldn't take the video back to {(s < 3600 ? $"{s / 60}" : $"{s / 3600}:{s / 60 % 60:00}")}:{s % 60:00}, " +
                      "where it was in the Popout.",
        (null, { } r) => $"PiPlay couldn't set the speed back to {r:0.##}.",
        _ => "PiPlay couldn't bring the video back as it was in the Popout.",
    };

    private void HideSourceNotice() => SourceNotice.Visibility = Visibility.Collapsed;

    private void SourceNoticeCloseButton_Click(object sender, RoutedEventArgs e) => HideSourceNotice();

    internal void ObserveProfileNavigation(ulong navigationId, string uri)
    {
        if (_pendingProfileTarget is not { } target) return;
        if (PopoutTargetResolver.MatchesAddress(target, uri))
            _profileNavigationId = navigationId;
        else if (_profileNavigationId is not null)
            _pendingProfileTarget = null;
    }

    private void ClearStalePendingReturnReplay(string? uri)
    {
        if (_pendingReturnReplay?.VideoId is not { Length: > 0 } pendingId) return;
        if (YouTubeUrlHelper.TryParse(uri, out var target) &&
            string.Equals(pendingId, target.VideoId, StringComparison.Ordinal)) return;

        _pendingReturnReplay = null;
        CompleteReturnTransition();
    }

    private async Task ReplayPendingReturnStateAsync()
    {
        if (_pendingReturnReplayInProgress) return;
        var state = _pendingReturnReplay;
        if (state is null)
        {
            CompleteReturnTransition();
            return;
        }

        if (!IsSourceWindowCurrent)
        {
            if (ReferenceEquals(_pendingReturnReplay, state)) _pendingReturnReplay = null;
            CompleteReturnTransition();
            return;
        }

        var core = Browser.CoreWebView2;
        if (core is null) return;

        _pendingReturnReplayInProgress = true;
        try
        {
            for (var attempt = 0; attempt < 12; attempt++)
            {
                // Re-validate every iteration: a navigation during the retry window can null/replace the
                // pending state (ClearStalePendingReturnReplay) or move the source off-target. The loop
                // holds `state` locally, so without this it would replay stale state onto the wrong page.
                if (!IsPendingReturnReplayCurrent(state)) return;
                if (!IsCurrentSourceReturnReplayTarget(core, state))
                {
                    if (ReferenceEquals(_pendingReturnReplay, state)) _pendingReturnReplay = null;
                    return;
                }

                var late = _lateSeek;
                var current = await ReadSourceStateAsync(core, late);
                if (!IsPendingReturnReplayCurrent(state)) return;
                late?.Correct(current);
                if (current is not null && current.VideoId == state.VideoId && IsCurrentSourceReturnReplayTarget(core, state))
                {
                    await ApplyReturnedPlaybackStateAsync(core, state, late, current);
                    if (ReferenceEquals(_pendingReturnReplay, state)) _pendingReturnReplay = null;
                    return;
                }

                await Task.Delay(250);
            }

            // Timed out waiting for the video element: clear the pending state so a later same-video
            // navigation cannot re-fire this replay.
            if (ReferenceEquals(_pendingReturnReplay, state)) _pendingReturnReplay = null;
            Log.Warn("Returned-video playback-state replay timed out waiting for the source video element.");
            SayNotAsInThePopout(null);   // the time is in the address, and still counts if a video comes
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_pendingReturnReplay, state)) _pendingReturnReplay = null;
            Log.Error("Returned-video playback-state replay failed.", ex);
            SayNotAsInThePopout(null);
        }
        finally
        {
            _pendingReturnReplayInProgress = false;
            if (_pendingReturnReplay is null) CompleteReturnTransition();
        }
    }

    private static bool IsCurrentSourceReturnReplayTarget(CoreWebView2 core, PlayerReturnState state) =>
        state.VideoId is not { Length: > 0 } expected ||
        (YouTubeUrlHelper.TryParse(core.Source, out var target) &&
         string.Equals(target.VideoId, expected, StringComparison.Ordinal));

    private bool IsPendingReturnReplayCurrent(PlayerReturnState state) =>
        ReferenceEquals(_pendingReturnReplay, state) && IsSourceWindowCurrent;

    /// <summary>What the wait does not bring. A pause goes with the wait: it comes as soon as the video plays.</summary>
    private async Task ApplyReturnedPlaybackStateAsync(CoreWebView2 core, PlayerReturnState state, LateSeek? late, PlayerState current)
    {
        (string, PlayerState)? after = late is null ? null : (late.Id, current);
        if (!await YouTubeDomBridge.ApplySoundAsync(core, state.Volume, state.Muted, after) && late is not null)
            late.Sound = (state.Volume, state.Muted);
        if (state.Paused == true || !IsPendingReturnReplayCurrent(state) || !IsCurrentSourceReturnReplayTarget(core, state)) return;
        if (late?.Sound is null && await YouTubeDomBridge.PlayAsync(core, unlessPlayed: true, after: after)) return;
        if (late is not null) WaitForPlay(core, late);
    }

    // --- The position and speed of a returned video (spec 14) ---

    private LateSeek? _lateSeek;
    private System.Windows.Threading.DispatcherTimer? _lateSeekTimer;
    private bool _lateSeekTickInProgress;
    internal TimeSpan LateSeekInterval { get; init; } = TimeSpan.FromMilliseconds(250);   // tests look more often

    // The marks that the Source's page keeps while the Popout has the video.
    private string? _listening;

    /// <summary>
    /// From now on the Source's page notes what someone picks in it. A slow page can take in a press after
    /// the return before it answers PiPlay's first look.
    /// </summary>
    private void ListenInSource(CoreWebView2 core)
    {
        _listening = Guid.NewGuid().ToString("N");
        _ = YouTubeDomBridge.ReadPlayerStateAsync(core, _listening);
    }

    /// <param name="play">Null leaves it as it is.</param>
    /// <param name="sound">Volume and mute before Source suppression or as set in the Popout.</param>
    private async Task RestoreSourceAsync(CoreWebView2 core, string? videoId, int? seconds, double? playbackRate, bool? play,
        (double? Volume, bool? Muted) sound)
    {
        if (videoId is null)
        {
            ForgetLateSeek();
            await YouTubeDomBridge.ApplySoundAsync(core, sound.Volume, sound.Muted);
            if (play == true && IsSourceWindowCurrent) await YouTubeDomBridge.PlayAsync(core);
            return;
        }

        var id = _listening ?? Guid.NewGuid().ToString("N");
        var late = new LateSeek(videoId, seconds, playbackRate, pause: play == false)
        {
            Id = id,
            Sound = sound,
        };
        if (play == true) WaitForPlay(core, late);
        BeginLateSeek(late);
        await LookAsync(core, late);
    }

    private void WaitForPlay(CoreWebView2 core, LateSeek late) =>
        late.Resume = seen => IsPopoutLaunchCurrent(core) && ReferenceEquals(_lateSeek, late)
            ? YouTubeDomBridge.PlayAsync(core, late.OpensPage, (late.Id, seen)) : Task.FromResult(true);

    private void BeginLateSeek(LateSeek late)
    {
        ForgetLateSeek();
        _lateSeek = late;
        if (_lateSeekTimer is null)
        {
            _lateSeekTimer = new() { Interval = LateSeekInterval };
            _lateSeekTimer.Tick += LateSeekTimer_Tick;
        }
        _lateSeekTimer.Start();
    }

    private void ForgetLateSeek()
    {
        var forgotten = _lateSeek;
        _lateSeek = null;
        _lateSeekTimer?.Stop();
        if (forgotten is not null && IsSourceWindowCurrent && TryGetSourceCore() is { } core)
            _ = YouTubeDomBridge.EndWaitAsync(core, forgotten.Id);
    }

    /// <summary>An address that names a time is somebody's choice, even if the page already has it.</summary>
    private void YieldLateSeekTo(string? opened)
    {
        if (YouTubeUrlHelper.TryParse(opened, out var target) && target.StartSeconds is not null) ForgetLateSeek();
    }

    private async void LateSeekTimer_Tick(object? sender, EventArgs e)
    {
        if (_lateSeek is not { } late || !IsSourceWindowCurrent || TryGetSourceCore() is not { } core)
        {
            ForgetLateSeek();
            return;
        }
        await LookAsync(core, late);
    }

    private async Task LookAsync(CoreWebView2 core, LateSeek late)
    {
        if (_lateSeekTickInProgress) return;
        _lateSeekTickInProgress = true;
        try
        {
            var done = await late.TryFinishAsync(core.Source,
                () => ReadSourceStateAsync(core, late),
                (seen, seconds, rate, pause) => YouTubeDomBridge.RetimeAsync(core, late.Id, seen, seconds, rate, pause),
                (seen, volume, muted) => YouTubeDomBridge.ApplySoundAsync(core, volume, muted, (late.Id, seen)));
            // While the page still loads it listens on: the sound is set last, unless someone has set it.
            if (!done || _pendingReturnReplay is not null || !ReferenceEquals(_lateSeek, late)) return;
            ForgetLateSeek();
            if (late.Missed is { } missed) SayNotAsInThePopout(missed.Seconds, missed.Rate);
        }
        catch (Exception ex)
        {
            Log.Error("The returned video's position could not be set.", ex);
            if (!ReferenceEquals(_lateSeek, late)) return;
            ForgetLateSeek();
            SayNotAsInThePopout(null);
        }
        finally
        {
            _lateSeekTickInProgress = false;
        }
    }

    private void Core_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
            NavigationPolicy.IsAllowed(uri))
        {
            // Keep allowed targets (YouTube / Google sign-in) inside the Source Window.
            YieldLateSeekTo(e.Uri);
            Browser.CoreWebView2.Navigate(e.Uri);
        }
        else
        {
            Log.Info($"Source new-window blocked, opening externally: {Log.RedactUrl(e.Uri)}");
            ExternalLinks.Open(e.Uri);
        }
    }

    private void Core_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        ShowSourceAddress(Browser.CoreWebView2.Source);
        ObserveMusicPlayer();
    }

    // A Music address can outlive the song in its player. Take a first look so that a later
    // launch can distinguish a lasting pair of names from a song that has just changed.
    private void ObserveMusicPlayer()
    {
        if (PlayerState.IsMusic(_sourceAddress) && TryGetSourceCore() is { } core)
            _ = ReadSourceStateAsync(core);
    }

    // YouTube moves between pages without loading one, so the box, Pop out video and the star follow
    // the address. It also does so by itself, which must not overwrite what someone is typing.
    private void ShowSourceAddress(string url)
    {
        if (url != _sourceAddress)
        {
            _sourceAddressSince = Environment.TickCount64;
            _musicPlayer = _musicAliasAtLaunch = null;
            HideSourceNotice();
        }
        _sourceAddress = url;
        SettleAddressBox();
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
    }

    /// <summary>What the Source's page plays, or null when it has no video.</summary>
    /// <param name="waiting">The position that waits, if this look is about it.</param>
    private async Task<PlayerState?> ReadSourceStateAsync(CoreWebView2 core, LateSeek? waiting = null)
    {
        var state = await YouTubeDomBridge.ReadPlayerStateAsync(core, waiting?.Id);
        if (!PlayerState.IsMusic(_sourceAddress)) return state;
        if (state is null || state.DocumentUrl != _sourceAddress || state.NewDocument || state.VideoId != _musicPlayer)
        {
            _musicAliasAtLaunch = null;
            _musicPlayer = state?.DocumentUrl == _sourceAddress ? state?.VideoId : null;
            _sourceAddressSince = Environment.TickCount64;
            return state;
        }
        // A return can use only the pair that was already established when the Popout opened.
        if (waiting is not null && (waiting.Id != _listening || state.VideoId != _musicAliasAtLaunch)) return state;
        return state.Settle(_sourceAddress, TimeSpan.FromMilliseconds(Environment.TickCount64 - _sourceAddressSince));
    }

    internal long SourceAddressSinceForTests { get => _sourceAddressSince; set => _sourceAddressSince = value; }

    /// <summary>Show the open page's address, unless someone is in the middle of typing another.</summary>
    private void SettleAddressBox()
    {
        // Switching to another app takes the keyboard but not the box's place: the text is still wanted.
        var inUse = UrlBox.IsKeyboardFocused || (_deactivated && UrlBox.IsFocused);
        if (inUse && UrlBox.Text != _settledBoxText) return;
        var shown = UrlBox.Text;
        ShowAddressInBox();
        // Typing must replace the new address like it would have replaced the old one.
        if (inUse && UrlBox.Text != shown) UrlBox.SelectAll();
    }

    /// <summary>
    /// What the address box holds while nobody types in it: the open page, for usability (we never
    /// *log* the query, see Log.RedactUrl). Home and a document that is no page leave it empty, so the
    /// hint shows what it takes. While the video plays in the Popout the hint says that instead.
    /// </summary>
    private void ShowAddressInBox()
    {
        var page = _sourceNavigationSuspended ? null : RetryAddress(_sourceAddress);
        _settledBoxText = page is null || ProfilePage.KindOf(page) == ProfilePageKind.Home ? string.Empty : page;
        UrlBox.Text = _settledBoxText;
        TextBoxHint.SetText(UrlBox, _sourceNavigationSuspended
            ? "Playing in the Popout"
            : "Search YouTube or paste a link");
    }

    internal void SourceAddressChangedForTests(string url)
    {
        _settings.LastUrl = url;
        ShowSourceAddress(url);
    }

    // --- Navigation entry points ---

    /// <summary>Navigate the Source Window, queuing until the browser is ready (used by single-instance hand-off).</summary>
    public void NavigateTo(string url) => NavigateInternal(url);

    private void NavigateInternal(string? input, YouTubeTarget? profileTarget = null)
    {
        HideSourceNotice();
        YieldLateSeekTo(input);
        _pendingProfileTarget = profileTarget;
        _profileNavigationId = null;
        if (!_browserReady || Browser.CoreWebView2 is null)
        {
            _pendingUrl = input;
            return;
        }

        var target = ResolveNavigationUrl(input);
        try { Browser.CoreWebView2.Navigate(target); }
        catch (Exception ex) { _pendingProfileTarget = null; Log.Error("Navigate failed.", ex); }
    }

    internal static string ResolveNavigationUrl(string? input)
    {
        input = (input ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(input)) return "https://www.youtube.com/";

        if (YouTubeUrlHelper.IsSupportedProfileUrl(input, out var normalized)) return normalized;

        if (Uri.TryCreate(input, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return input;
        }

        // Anything else: treat as a YouTube search.
        return "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(input);
    }

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        Prompt.IgnoreHeld(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape)
        {
            ShowAddressInBox();
            // With nothing focused no key reaches the window, and F6 or Ctrl+L would be dead.
            // The window itself takes the keyboard; it would hand it back to the box it remembers.
            FocusManager.SetFocusedElement(this, this);
            if (Keyboard.Focus(this) != this) Keyboard.ClearFocus();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        _settledBoxText = UrlBox.Text;   // sent: the page it opens may show its own address
        NavigateInternal(UrlBox.Text);
        e.Handled = true;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Browser.CoreWebView2?.CanGoBack == true) Browser.CoreWebView2.GoBack();
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e) => Browser.CoreWebView2?.Reload();

    private void HomeButton_Click(object sender, RoutedEventArgs e) => NavigateInternal("https://www.youtube.com/");

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var focusAddress = (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) ||
                           (e.Key == Key.F6 && Keyboard.Modifiers == ModifierKeys.None) ||
                           (e.SystemKey == Key.D && Keyboard.Modifiers == ModifierKeys.Alt);
        if (!focusAddress || !SourceCommandsAvailable) return;

        UrlBox.Focus();
        UrlBox.SelectAll();
        e.Handled = true;
    }

    private void SourceToolbar_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplySourceToolbarLayout(e.NewSize.Width);

    /// <summary>
    /// Pick the most relaxed tier that still leaves the URL box its minimum width here: the fixed
    /// columns are measured at the current density and channel instead of trusting width breakpoints
    /// (the old 980/840 thresholds starved the URL box on denser presets and the Stable title).
    /// </summary>
    internal void ApplySourceToolbarLayout(double width)
    {
        if (width <= 0) return;

        var urlFloor = UrlBox.MinWidth + UrlBox.Margin.Left + UrlBox.Margin.Right;
        foreach (var tier in new[] { SourceToolbarTier.Full, SourceToolbarTier.Compact, SourceToolbarTier.Narrow })
        {
            if (FixedToolbarWidth(tier) + urlFloor <= width)
            {
                ApplySourceToolbarTier(tier);
                InvalidateToolbarMeasure();
                return;
            }
        }
        ApplySourceToolbarTier(SourceToolbarTier.Tight);
        InvalidateToolbarMeasure();
    }

    /// <summary>
    /// Measure() is a no-op while an element is clean at the same constraint, so the candidate-tier
    /// probes below would otherwise read DesiredSize values left by an earlier tier (a hidden label
    /// stays "wide" until something forces its button to re-measure). Invalidate the whole toolbar
    /// subtree around each probe and after the final tier is applied.
    /// </summary>
    private void InvalidateToolbarMeasure()
    {
        InvalidateMeasureDeep(SourceToolbar);
    }

    private static void InvalidateMeasureDeep(UIElement element)
    {
        element.InvalidateMeasure();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            if (VisualTreeHelper.GetChild(element, i) is UIElement child) InvalidateMeasureDeep(child);
        }
    }

    /// <summary>Width the toolbar's fixed (non-URL) columns need when <paramref name="tier"/> is applied.</summary>
    private double FixedToolbarWidth(SourceToolbarTier tier)
    {
        ApplySourceToolbarTier(tier);
        InvalidateToolbarMeasure();
        var infinite = new Size(double.PositiveInfinity, 52);
        var fixedWidth = 0.0;
        foreach (var child in SourceToolbar.Children.OfType<FrameworkElement>())
        {
            if (Grid.GetColumn(child) == 2) continue;   // the URL column takes whatever is left
            child.Measure(infinite);
            fixedWidth += child.DesiredSize.Width;
        }
        return fixedWidth;
    }

    internal void ApplySourceToolbarTier(SourceToolbarTier tier)
    {
        _toolbarTier = tier;
        UpdatePinnedHint();   // before any measurement: the hint counts towards the brand column
        var compact = tier >= SourceToolbarTier.Compact;
        SourceBrandGroup.Visibility = tier >= SourceToolbarTier.Tight ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Visibility = tier >= SourceToolbarTier.Narrow ? Visibility.Collapsed : Visibility.Visible;
        ChannelTag.Visibility = _channelTitled && tier < SourceToolbarTier.Narrow
            ? Visibility.Visible
            : Visibility.Collapsed;
        ProfilesButton.Width = tier switch
        {
            SourceToolbarTier.Tight => ProfilesTightWidth,
            SourceToolbarTier.Compact or SourceToolbarTier.Narrow => ProfilesCompactWidth,
            _ => ProfilesFullWidth,
        };
        // The widths are picked for 30 DIP icon buttons. A denser theme's star grows, and the group
        // grows with it, so the header keeps its steps.
        var star = TryFindResource("DensityIconButtonSize") is double size ? size : 30;
        SourceProfileGroup.Margin = new Thickness(2, 0, Math.Max(2, star - 28), 0);
        // An open Popout adds a button. At 760 the 36 DIP buttons of Soft Glass have room for it only
        // without gaps.
        var tight = tier >= SourceToolbarTier.Tight;
        PinToggle.Margin = AutoToggle.Margin = tight ? new Thickness(0) : new Thickness(4, 0, 4, 0);
        ShowPopoutButton.Margin = tight ? new Thickness(0) : new Thickness(2, 0, 2, 0);
        PopOutButton.Margin = tight ? new Thickness(2, 6, 2, 6) : new Thickness(4, 6, 6, 6);
        PopOutButtonText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        PopOutButtonIcon.Margin = compact ? new Thickness(0) : new Thickness(0, 0, 8, 0);
        if (compact)
        {
            PopOutButton.Padding = new Thickness(8, 0, 8, 0);
        }
        else
        {
            PopOutButton.ClearValue(Control.PaddingProperty);
        }
    }

    // --- Pin / topmost (spec 6.3) ---

    // True while code seeds Pin/Auto IsChecked programmatically (ctor, popout suspension/restore,
    // profile application). Those assignments must not run the user-action handlers.
    private bool _seedingSourceToggles;

    private void SeedSourceToggleChecked(ToggleButton toggle, bool value)
    {
        _seedingSourceToggles = true;
        toggle.IsChecked = value;
        _seedingSourceToggles = false;
    }

    // Checked/Unchecked, not Click: every activation path (mouse, keyboard, UI Automation's
    // Toggle pattern) changes IsChecked, and a mouse click fires exactly one of the two.
    private void PinToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingSourceToggles || _sourcePinSuspendedForPopout) return;
        ApplyTopmost(PinToggle.IsChecked == true);
        _settings.MainWindow.Topmost = Topmost;
        SaveSettings();
    }

    private void ApplyTopmost(bool on)
    {
        if (_sourcePinSuspendedForPopout)
        {
            _sourceTopmostBeforePopout = on;
            Topmost = false;
            SeedSourceToggleChecked(PinToggle, false);
            SetSourcePinned(false);
            UpdateSourcePinAffordance(false);
            return;
        }

        Topmost = on;
        SeedSourceToggleChecked(PinToggle, on);
        SetSourcePinned(on);
        UpdateSourcePinAffordance(on);
    }

    /// <summary>
    /// The pinned hint costs header width, and no resize follows a Pin change. Re-pick the header step
    /// for the width the header already has; otherwise switching Pin on next to a step's edge leaves
    /// the hint in a step with no room for it and the address box is clipped until the next resize,
    /// and switching it off leaves the header a step tighter than it needs to be.
    /// </summary>
    private void SetSourcePinned(bool pinned)
    {
        var changed = _sourcePinned != pinned;
        _sourcePinned = pinned;
        UpdatePinnedHint();
        if (changed) RefreshToolbarTier();
    }

    /// <summary>
    /// The "• Pinned" hint rides in the brand column, so it costs header width. It shows only while
    /// the tier has room for it (Full and Compact). Once the header is narrowing the hint steps away
    /// before the brand does: the pin button already shows the pinned state, and keeping the hint
    /// pushed a pinned window to the tightest tier a few DIP sooner, losing the brand and squeezing
    /// the profile list while the address box had room to spare.
    /// </summary>
    private void UpdatePinnedHint() =>
        PinnedHint.Visibility = _sourcePinned && _toolbarTier < SourceToolbarTier.Narrow
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void SuspendSourcePinForPopout()
    {
        if (_sourcePinSuspendedForPopout) return;
        _sourceTopmostBeforePopout = Topmost;
        _sourcePinSuspendedForPopout = true;
        PinToggle.IsEnabled = false;
        Topmost = false;
        SeedSourceToggleChecked(PinToggle, false);
        SetSourcePinned(false);
        UpdateSourcePinAffordance(false);
    }

    private void RestoreSourcePinAfterPopout()
    {
        if (!_sourcePinSuspendedForPopout)
        {
            PinToggle.IsEnabled = true;
            ApplyTopmost(Topmost);
            return;
        }

        var restoreTopmost = _sourceTopmostBeforePopout;
        _sourcePinSuspendedForPopout = false;
        PinToggle.IsEnabled = true;
        ApplyTopmost(restoreTopmost);
    }

    private void UpdateSourcePinAffordance(bool pinned)
    {
        var label = pinned
            ? "Unpin Source Window from top"
            : "Pin Source Window on top";
        PinToggle.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(PinToggle, label);
    }

    private void CaptureSourceTopmostPreferenceForClose()
    {
        _settings.MainWindow.Topmost = _sourcePinSuspendedForPopout
            ? _sourceTopmostBeforePopout
            : Topmost;
    }

    internal bool SavedSourceTopmostForTests => _settings.MainWindow.Topmost;
    internal bool SavedAutoPopoutForTests => _settings.AutoPopout;
    internal void SuspendSourcePinForPopoutForTests() => SuspendSourcePinForPopout();
    internal void RestoreSourcePinAfterPopoutForTests() => RestoreSourcePinAfterPopout();
    internal void CaptureSourceTopmostPreferenceForCloseForTests() => CaptureSourceTopmostPreferenceForClose();

    private void ApplySourceAppearance()
    {
        ApplySourceAppearance(ResolvedAccentColor);
    }

    private void ApplySourceAppearance(string accentColor)
    {
        // One contrast-safe presentation accent drives the Source Pin and pinned hint. The persisted
        // Theme.AccentColor remains exact; SurfaceHover is the live floor used by the shared resources.
        var pinBrush = ToggleAccent.ResolveCheckedBrush(accentColor);
        ToggleAccent.SetCheckedBrush(PinToggle, pinBrush);
        ToggleAccent.SetCheckedBrush(AutoToggle, pinBrush);
        // The hint is small accent TEXT: it wears the AA-grade AccentText token derived for this
        // same accent, not the 3:1 presentation accent the pin glyph uses.
        PinnedHint.Foreground =
            (Application.Current.TryFindResource("AccentText") as SolidColorBrush) ?? pinBrush;
    }

    // --- Auto: auto-popout on playback (spec §6.1) ---

    private void AutoToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingSourceToggles) return;
        var on = AutoToggle.IsChecked == true;
        _settings.AutoPopout = on;
        UpdateSourceAutoAffordance(on);
        UpdateSourceCommandAvailability();
        SaveSettings();
        UpdateAutoDetector();
    }

    /// <summary>Reflect the Auto setting on the toolbar toggle (no side effects on the detector).</summary>
    private void ApplyAuto(bool on)
    {
        SeedSourceToggleChecked(AutoToggle, on);
        UpdateSourceAutoAffordance(on);
    }

    private void UpdateSourceAutoAffordance(bool on)
    {
        var state = on ? "On" : "Off";
        AutoToggle.ToolTip = $"Automatically pop out videos when playback starts ({state})";
        System.Windows.Automation.AutomationProperties.SetName(AutoToggle, $"Auto popout ({state})");
    }

    /// <summary>Start/stop the playback detector to match the Auto setting and browser readiness.</summary>
    private void UpdateAutoDetector()
    {
        if (_browserReady && _settings.AutoPopout)
        {
            if (_autoTimer is null)
            {
                _autoTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(250),   // matches PlayerWindow._syncTimer
                };
                _autoTimer.Tick += AutoTimer_Tick;
            }
            // Clear the de-dup on (re)enable so Auto immediately pops the video already playing.
            _autoLastHandledVideoId = null;
            _autoSuppressionFailedVideoId = null;
            _autoTimer.Start();
        }
        else
        {
            _autoTimer?.Stop();
        }
    }

    private async void AutoTimer_Tick(object? sender, EventArgs e)
    {
        // One tick at a time (a slow DOM read must not stack); skip while a popout owns the source.
        if (_autoTickInProgress) return;
        if (!_browserReady || !_settings.AutoPopout || _pendingProfileTarget is not null) return;
        if (_popoutInProgress || _returnInProgress || _player is not null || _clearingBrowserData) return;
        var core = Browser.CoreWebView2;
        if (core is null) return;

        _autoTickInProgress = true;
        try
        {
            var src = core.Source;
            YouTubeUrlHelper.TryParse(src, out var target);

            if (!string.IsNullOrEmpty(_autoSuppressionFailedVideoId))
            {
                if (string.Equals(target.VideoId, _autoSuppressionFailedVideoId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // A new Source video is a new Auto edge; the old failure must not suppress it.
                _autoSuppressionFailedVideoId = null;
            }

            var isWatchVideo = YouTubeUrlHelper.IsWatchUrl(src);
            if (!AutoPopoutPolicy.NeedsPlayerState(
                    autoEnabled: true,
                    isWatchVideo,
                    currentVideoId: target.VideoId,
                    lastHandledVideoId: _autoLastHandledVideoId,
                    popoutActive: _popoutInProgress || _returnInProgress || _player is not null))
            {
                return;
            }

            var state = await ReadSourceStateAsync(core);
            var decision = AutoPopoutPolicy.Decide(
                autoEnabled: true,
                state,
                isWatchVideo,
                currentVideoId: target.VideoId,
                lastHandledVideoId: _autoLastHandledVideoId,
                popoutActive: _popoutInProgress || _returnInProgress || _player is not null);

            if (decision == AutoPopDecision.Pop && _pendingProfileTarget is null && _settings.AutoPopout)
            {
                Log.Info("Auto: playback detected on a new video; starting Video Popout.");
                // Carry the exact identity Auto just evaluated into launch. Re-resolving through a
                // stale YouTube SPA canonical can silently substitute another video and break the
                // once-per-video return latch.
                await StartVideoPopoutAsync(target);
            }
        }
        catch (Exception ex)
        {
            // Best-effort, per the DOM-bridge contract (Q-6): a hiccup means no auto-pop, never a crash.
            Log.Error("Auto-popout detector tick failed.", ex);
        }
        finally
        {
            _autoTickInProgress = false;
        }
    }

    // --- Profiles (spec 17) ---

    /// <summary>Bring everything that shows the profile list or the active profile up to date.</summary>
    private void RefreshProfiles()
    {
        UpdateProfilesButton();
        // A profile's pin governs Popout launches only; the main window keeps its own Pin (spec 17).
        ApplyTopmost(_settings.MainWindow.Topmost);
        UpdateSourceCommandAvailability();
        ApplyResolvedAccent();
    }

    private void UpdateProfilesButton()
    {
        var name = ActiveProfile?.Name;
        ProfilesButtonRail.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        ProfilesButtonText.Text = name ?? "Profiles";
        ProfilesButtonText.SetResourceReference(TextBlock.ForegroundProperty,
            name is null ? "AccentShellText" : "TextPrimary");
        ProfilesButton.ToolTip = name ?? "Profiles";
        System.Windows.Automation.AutomationProperties.SetName(ProfilesButton,
            name is null ? "Profiles. None active" : $"Profiles. Active: {name}");
    }

    // --- The profile panel ---

    private void WireProfilePanel()
    {
        ProfilePanel.OpenRequested += profile =>
        {
            CloseProfilePanel(focusButton: true);
            OpenProfile(profile);
        };
        ProfilePanel.EditRequested += profile =>
        {
            CloseProfilePanel(focusButton: true);
            EditProfile(profile, this);
        };
        ProfilePanel.SaveRequested += async () =>
        {
            CloseProfilePanel(focusButton: true);
            await SaveProfileCoreAsync(this);
        };
        ProfilePanel.DismissRequested += () => CloseProfilePanel(focusButton: true);

        // The popup stays where it opened, so it goes when the keyboard or the window leaves it.
        ProfilePanel.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false) CloseProfilePanel();
        };
        void ClosePanel() => CloseProfilePanel(focusButton: ProfilePanel.IsKeyboardFocusWithin);
        Deactivated += (_, _) => ClosePanel();
        LocationChanged += (_, _) => ClosePanel();
        SizeChanged += (_, _) => ClosePanel();
        StateChanged += (_, _) => ClosePanel();
    }

    // The popup's own IsOpen reads false until the window has loaded, so the button keeps the state.
    private bool ProfilePanelShowing => ProfilesButton.Tag is not null;

    private void ProfilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilePanelShowing) CloseProfilePanel(focusButton: true);
        else OpenProfilePanel();
    }

    // Enter and Space already click the button.
    private void ProfilesButton_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.F4)) return;
        OpenProfilePanel();
        e.Handled = true;
    }

    private void OpenProfilePanel()
    {
        if (!ProfileCommandsAvailable) return;
        ProfilePanel.Load(_settings.Profiles, ActiveProfile, SaveProfileRefusalReason());
        ProfilePanel.MaxListHeight = ProfileListRoom();
        var offset = (double)FindResource("PopupHorizontalOffset");
        // With "right-handed" menu alignment Windows lines a popup up with its target's right edge.
        if (SystemParameters.MenuDropAlignment)
        {
            ProfilePanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            offset += ProfilePanel.DesiredSize.Width - ProfilesButton.Width;
        }
        ProfilesPopup.HorizontalOffset = offset;
        ProfilesButton.Tag = "Open";
        // The click that closes the panel must not reach the button and open it again.
        ProfilesButton.IsHitTestVisible = false;
        ProfilesPopup.IsOpen = true;
    }

    /// <summary>How tall the list may be before it would leave the screen below the button.</summary>
    private double ProfileListRoom()
    {
        const double frame = 32;   // the panel's border and padding, its shadow, and air at the edge
        var room = SystemParameters.WorkArea.Height / 2;
        if (PresentationSource.FromVisual(ProfilesButton) is { CompositionTarget: { } target } &&
            WindowPlacementService.TryCapture(this)?.MonitorWorkArea is { } work)
        {
            var below = ProfilesButton.PointToScreen(new Point(0, ProfilesButton.ActualHeight)).Y;
            room = (work.Y + work.Height - below) / target.TransformToDevice.M22 - frame;
        }
        return Math.Max(96, room);
    }

    private void CloseProfilePanel(bool focusButton = false)
    {
        if (!ProfilePanelShowing) return;
        ProfilesPopup.IsOpen = false;
        ReleaseProfilesButton();
        if (focusButton) ProfilesButton.Focus();
    }

    private void ProfilesPopup_Opened(object? sender, EventArgs e) => ProfilePanel.FocusHighlight();

    // Also reached when a click elsewhere closes the panel.
    private void ProfilesPopup_Closed(object? sender, EventArgs e)
    {
        if (ProfilesPopup.IsOpen) return;
        ReleaseProfilesButton();
        if (ProfilePanel.IsKeyboardFocusWithin) ProfilesButton.Focus();
    }

    private void ReleaseProfilesButton()
    {
        ProfilesButton.Tag = null;
        ProfilesButton.IsHitTestVisible = true;
    }

    private bool? _canGoBackForTests;

    internal void UpdateSourceCommandAvailabilityForTests() => UpdateSourceCommandAvailability();

    internal void SetCanGoBackForTests(bool? canGoBack)
    {
        _canGoBackForTests = canGoBack;
        UpdateSourceCommandAvailability();
    }

    private bool SourceCommandsAvailable =>
        !_sourceNavigationSuspended && !_returnInProgress && !_popoutInProgress &&
        IsSourceWindowCurrent && RuntimeErrorPanel.Visibility != Visibility.Visible;

    private bool ProfileCommandsAvailable =>
        !_returnInProgress && !_popoutInProgress &&
        IsSourceWindowCurrent && RuntimeErrorPanel.Visibility != Visibility.Visible;

    /// <summary>Hidden Source content cannot keep accepting navigation, while Profiles stay usable.</summary>
    private void UpdateSourceCommandAvailability()
    {
        var enabled = SourceCommandsAvailable;
        var profileEnabled = ProfileCommandsAvailable;
        SourceNavigationGroup.IsEnabled = enabled;
        SourceProfileGroup.IsEnabled = profileEnabled;
        BackButton.IsEnabled = enabled && (_canGoBackForTests ?? (TryGetSourceCore()?.CanGoBack ?? false));
        ReloadButton.IsEnabled = enabled;
        HomeButton.IsEnabled = enabled;
        UrlBox.IsEnabled = enabled;
        ProfilesButton.IsEnabled = profileEnabled;
        if (!profileEnabled) CloseProfilePanel();
        UpdateSaveProfileCommands(profileEnabled);
        AutoToggle.IsEnabled = enabled || (_sourceNavigationSuspended && profileEnabled && AutoToggle.IsChecked == true);
        SettingsButton.IsEnabled = !_returnInProgress && !_privacyActionInProgress && !_mainWindowClosing;
    }

    /// <summary>Open a profile, or none at all: the active profile, its accent and its page (spec 17).</summary>
    internal void OpenProfile(Profile? profile)
    {
        if (profile is null)
        {
            _pendingProfileTarget = null;
            ProfileAccentService.ClearActiveProfile(_settings);
            ApplyResolvedAccent();
            ApplyTopmost(_settings.MainWindow.Topmost);
            SaveSettings();
            UpdateProfilesButton();
            UpdateSourceCommandAvailability();
            return;
        }

        var playable = YouTubeUrlHelper.TryParse(profile.Url, out var target) &&
            PopoutLaunchPolicy.IsLaunchableTarget(target);
        if (_player is not null && !playable)
        {
            PlaceholderNoteText.Text = "Bring the video back before opening a browse-only profile.";
            PlaceholderNoteText.Visibility = Visibility.Visible;
            return;
        }

        ProfileAccentService.SetActiveProfile(_settings, profile);
        ApplyResolvedAccent();
        SaveSettings();
        // A profile's pin governs Popout launches only; the main window keeps its own Pin (spec 17).
        ApplyTopmost(_settings.MainWindow.Topmost);
        UpdateProfilesButton();
        UpdateSourceCommandAvailability();

        if (_player is not null)
        {
            var presentation = PopoutPresentationPolicy.ResolveEffectivePresentation(
                profile.Presentation, _settings.Player.FocusedPresentation);
            PlaceholderNoteText.Visibility = Visibility.Collapsed;
            var (pin, placement) = HandPopoutTo(profile, target);
            LastPopoutMoveForTests = placement;
            _player.RetargetInPlace(target, pin, placement, presentation);
            return;
        }

        NavigateInternal(profile.Url, playable ? target : null);
    }

    private async void SaveProfileButton_Click(object sender, RoutedEventArgs e) =>
        await SaveOrEditOpenPageAsync(this);

    private async void PlaceholderSaveProfileButton_Click(object sender, RoutedEventArgs e) =>
        await SaveOrEditOpenPageAsync(this);

    private async void Player_SaveProfileRequested(object? sender, EventArgs e) =>
        await SaveOrEditOpenPageAsync(_player ?? (Window)this);

    private void Player_AddressChanged(object? sender, EventArgs e) => UpdateSourceCommandAvailability();

    private const string SavedProfileTooltip = "Saved. Edit this profile";
    private const string SaveProfileTooltip = "Save as profile";
    private const string PlaceholderSaveProfileTooltip = "Save the active Popout video or playlist as a profile";
    private const string SaveProfileNotSavableHint = "Open a video, playlist or channel to save it";

    /// <summary>The page the star and Save act on: the open Popout's when there is one.</summary>
    private string? OpenPageUrl =>
        _player is null ? TryGetSourceCore()?.Source ?? _settings.LastUrl : _player.CurrentLiveUrl;

    private string? SaveProfileRefusalReason() =>
        ProfilePage.IsSavable(OpenPageUrl) ? null : SaveProfileNotSavableHint;

    private void UpdateSaveProfileCommands(bool profileEnabled)
    {
        _savedProfile = ProfilePage.FindSaved(_settings.Profiles, OpenPageUrl, ActiveProfile);
        var refusal = SaveProfileRefusalReason();

        var tip = _savedProfile is not null ? SavedProfileTooltip : refusal ?? SaveProfileTooltip;
        SaveProfileIcon.IsFilled = _savedProfile is not null;
        SaveProfileButton.IsEnabled = profileEnabled && (_savedProfile is not null || refusal is null);
        SaveProfileButton.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(SaveProfileButton,
            _savedProfile is not null ? SavedProfileTooltip : SaveProfileTooltip);

        var label = _savedProfile is not null ? "Edit profile" : SaveProfileTooltip;
        PlaceholderSaveProfileButton.Content = label;
        System.Windows.Automation.AutomationProperties.SetName(PlaceholderSaveProfileButton, label);
        PlaceholderSaveProfileButton.IsEnabled = SaveProfileButton.IsEnabled;
        PlaceholderSaveProfileButton.ToolTip =
            _savedProfile is not null ? SavedProfileTooltip : refusal ?? PlaceholderSaveProfileTooltip;

        _player?.ShowPageSaved(_savedProfile is not null);
    }

    /// <summary>The star, the card's button and the Popout's own Save button.</summary>
    private async Task SaveOrEditOpenPageAsync(Window dialogOwner)
    {
        if (!ProfileCommandsAvailable) return;
        UpdateSourceCommandAvailability();   // the page may have moved since the last report
        if (_savedProfile is null)
        {
            await SaveProfileCoreAsync(dialogOwner);
            return;
        }
        EditProfile(_savedProfile, dialogOwner);
        // Deleted, and the page cannot be saved again: the star is off, so its neighbour takes the keyboard.
        if (IsActive && !SaveProfileButton.IsEnabled) ProfilesButton.Focus();
    }

    internal void SetLastUrlForTests(string url) => _settings.LastUrl = url;

    private async Task SaveProfileCoreAsync(Window dialogOwner)
    {
        if (_savingProfile || !ProfileCommandsAvailable) return;
        _savingProfile = true;
        try
        {
            string? candidateUrl;
            string suggestedTitle;
            bool? profileTopmost;
            PlacementData? profileBounds;

            var fromPopout = _player is not null;
            if (_player is not null)
            {
                candidateUrl = _player.CurrentLiveUrl;
                suggestedTitle = PlayerWindow.CleanStageTitle(_player.CurrentDocumentTitle);
                profileTopmost = _player.Topmost;
                profileBounds = CaptureOpenPopoutPlace() ?? _settings.Player.Placement;
            }
            else
            {
                var core = TryGetSourceCore();
                candidateUrl = core?.Source ?? _settings.LastUrl;
                if (core is not null && !YouTubeUrlHelper.TryParse(candidateUrl, out _))
                {
                    var canonical = await YouTubeDomBridge.ReadCanonicalUrlAsync(core);
                    if (YouTubeUrlHelper.TryParse(canonical, out var canonicalTarget))
                        candidateUrl = YouTubeUrlHelper.BuildWatchUrl(canonicalTarget);
                }
                suggestedTitle = PlayerWindow.CleanStageTitle(core?.DocumentTitle);
                // No live Popout to capture from: leave the pin and placement unset so a new
                // profile inherits them and an overwrite keeps its own saved values (spec 17).
                profileTopmost = null;
                profileBounds = null;
            }

            var popout = fromPopout
                ? new PopoutSnapshot(profileTopmost ?? false, profileBounds)
                : null;
            if (!ProfilePage.IsSavable(candidateUrl) ||
                !YouTubeUrlHelper.IsSupportedProfileUrl(candidateUrl, out var normalizedUrl))
            {
                // No modal here any more — the save actions are disabled with a
                // tooltip reason while the page is not a savable target (UpdateSourceCommandAvailability).
                return;
            }

            var active = ActiveProfile;
            var choice = AskSaveProfile(dialogOwner, new SaveProfileRequest(
                normalizedUrl,
                suggestedTitle,
                ProfilePage.SuggestName(suggestedTitle),
                ProfileAccentService.PickDistinctProfileAccent(_settings, EffectiveAccentColor),
                EffectiveAccentColor,
                popout,
                active is not null && !ProfilePage.IsSamePage(active.Url, normalizedUrl) ? active.Name : null,
                (dialog, name) => ProfileService.Find(_settings, name) is null || Prompt.AskConfirm(
                    dialog, "Replace profile?", $"A profile named \"{name}\" already exists. Replace it?", "Replace")));
            if (choice is null) return;
            if (choice.UpdateInstead)
            {
                if (active is not null && !UpdateProfilePage(active, normalizedUrl)) SayNotSaved(dialogOwner);
                return;
            }

            // Unchecked, a new profile leaves pin and window unset and a replaced one keeps its own.
            if (!choice.RememberWindow) (profileTopmost, profileBounds) = (null, null);
            if (!StoreSavedProfile(choice.Name, normalizedUrl, profileTopmost, profileBounds,
                    choice.Color, choice.ColorPicked))
            {
                SayNotSaved(dialogOwner);
            }
        }
        finally
        {
            _savingProfile = false;
        }
    }

    /// <summary>Keep a saved profile and make it active. False when settings.json cannot be written.</summary>
    internal bool StoreSavedProfile(
        string name, string url, bool? topmost, PlacementData? bounds, string? color, bool colorPicked)
    {
        var fromPopout = _player is not null;
        if (fromPopout) StoreOpenPlayerWindow();
        var saved = ProfileService.CreateQuickSaveProfile(
            ProfileService.Find(_settings, name), name, url, topmost, color, bounds, colorPicked);
        return ChangeProfiles("Profile saved.", () =>
        {
            ProfileService.Save(_settings, saved);
            ProfileAccentService.SetActiveProfile(_settings, saved);
            // Without its window and pin the save holds none of them, and they go back where they came from.
            if (fromPopout && topmost is not null) _popoutOrigin = _popoutOrigin.Adopt(saved);
        });
    }

    /// <summary>
    /// Change the profiles and write them. False when settings.json cannot be written; then nothing has
    /// changed, so a later save cannot bring back what the user was told is not saved.
    /// </summary>
    private bool ChangeProfiles(string done, Action change)
    {
        var (profiles, active, origin) = (_settings.Profiles, _settings.ActiveProfileName, _popoutOrigin);
        _settings.Profiles = profiles.ToList();
        change();
        var written = _settingsService.SaveProfiles(_settings);
        if (written)
        {
            ForgetWarnings();
            Log.Info(done);
        }
        else (_settings.Profiles, _settings.ActiveProfileName, _popoutOrigin) = (profiles, active, origin);
        RefreshProfiles();
        return written;
    }

    /// <summary>"Update instead": the profile keeps everything but the page it opens.</summary>
    private bool UpdateProfilePage(Profile profile, string url)
    {
        var current = ProfileService.Find(_settings, profile.Name);
        if (current is null) return true;
        var updated = new Profile
        {
            Name = current.Name,
            Url = url,
            Presentation = current.Presentation,
            AccentColor = current.AccentColor,
            Topmost = current.Topmost,
            Bounds = current.Bounds,
        };
        return ChangeProfiles("Profile page updated.",
            () => ProfileService.Update(_settings, current.Name, updated));
    }

    // Tests answer the dialogs; the app shows them.
    internal Action<Window, string> WarnNotSaved { get; set; } = (owner, why) =>
        Prompt.ShowInfo(owner, "Not saved", why);
    internal Func<Window, SaveProfileRequest, SaveProfileChoice?> AskSaveProfile { get; set; } = ProfileDialogs.AskSave;
    internal Func<Window, EditProfileRequest, EditProfileChoice?> AskEditProfile { get; set; } = ProfileDialogs.AskEdit;

    private void SayNotSaved(Window asker, string why = SettingsService.NotWritten)
    {
        if (_settings.IsStandIn && _settingsService.ExternalVersion is { } version)
        {
            _queuedWarnings.Remove(version);
            _reportedVersions.Add(version);
        }
        WarnNotSaved(ReferenceEquals(asker, _player) ? asker : this,   // a Popout can close behind its own dialog
            _settings.IsStandIn ? SettingsService.NotSaved(_settings) : why);
    }

    private bool Save(bool wait = false)
    {
        var written = _settingsService.Save(_settings, wait);
        if (written) ForgetWarnings();
        return written;
    }

    private void ForgetWarnings()
    {
        _queuedWarnings.Clear();
        _reportedVersions.Clear();
    }

    /// <summary>
    /// Write what changes without a dialog: Pin, Auto, the active profile, window places. The next save
    /// makes good a write that failed. That nothing is saved any more is said once, when PiPlay is idle.
    /// </summary>
    private void SaveSettings()
    {
        // Continue already explained a session that never managed to read the file.
        if (Save() || !_settings.IsStandIn || _settingsService.ExternalVersion is not { } version ||
            _reportedVersions.Contains(version) || !_queuedWarnings.Add(version)) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_queuedWarnings.Remove(version) || _mainWindowClosing || !_settings.IsStandIn) return;
            _reportedVersions.Add(version);
            WarnNotSaved(this, SettingsService.NotSaved(_settings));
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void EditProfile(Profile original, Window dialogOwner)
    {
        if (_savingProfile || !ProfileCommandsAvailable) return;
        _savingProfile = true;   // a double click in the Focused view asks twice
        try { AskAndApplyEdit(original, dialogOwner); }
        finally { _savingProfile = false; }
    }

    private void AskAndApplyEdit(Profile original, Window dialogOwner)
    {
        var isActive = ReferenceEquals(original, ActiveProfile);

        var choice = AskEditProfile(dialogOwner, new EditProfileRequest(
            original,
            EffectiveAccentColor,
            DefaultFocused: _settings.Player.FocusedPresentation,
            DefaultTopmost: _settings.Player.Topmost,
            OpenPopoutPlace: CaptureOpenPopoutPlace(),
            DefaultPlace: _settings.Player.Placement,
            AccentPreview: isActive ? QueueAccentPreview : null,
            ConfirmDelete: dialog => Prompt.AskConfirm(dialog, "Delete profile?",
                $"Delete the profile \"{original.Name}\"? This can't be undone.", "Delete", danger: true)));
        CancelQueuedAccentPreview();
        if (choice?.Edited is not { } updated)
        {
            var kept = choice is not null && !DeleteProfile(original);
            ApplyResolvedAccent();
            if (kept) SayNotSaved(dialogOwner);
            return;   // deleted, or cancelled
        }

        // A rename that collides is a different situation from a quick-save over the same name, so
        // this says what happened, not what the user typed.
        if (!ApplyProfileEdit(original, updated, () => Prompt.AskConfirm(dialogOwner, "Replace profile?",
                "A profile with this name already exists. Replace it?", "Replace")))
        {
            SayNotSaved(dialogOwner);
        }
    }

    /// <summary>False when settings.json cannot be written; then nothing has changed.</summary>
    internal bool ApplyProfileEdit(Profile original, Profile updated, Func<bool> mayReplace)
    {
        var replaces = !string.Equals(original.Name, updated.Name, StringComparison.OrdinalIgnoreCase) &&
            ProfileService.Find(_settings, updated.Name) is not null;
        if (replaces && !mayReplace())
        {
            ApplyResolvedAccent();
            return true;
        }

        if (!ChangeProfiles("Profile edited.", () =>
            {
                var wasOwner = _popoutOrigin.Is(original.Name);
                // The profile being replaced is gone, even though its name lives on.
                if (replaces && !wasOwner) ForgetPopoutOwner(updated.Name);
                ProfileService.Update(_settings, original.Name, updated, overwrite: replaces);
                ProfileAccentService.RenameActiveProfileIfMatches(_settings, original.Name, updated.Name);
                if (wasOwner) _popoutOrigin = _popoutOrigin.Adopt(updated);
            }))
        {
            return false;
        }

        // An edited address takes effect immediately for the active profile, through the same
        // navigation path selecting it uses; an open Popout keeps its playback.
        if (string.Equals(_settings.ActiveProfileName, updated.Name, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(original.Url, updated.Url, StringComparison.Ordinal))
        {
            ApplyEditedProfileAddress(updated.Url);
        }
        return true;
    }

    /// <summary>
    /// Navigate the Source to a profile address edited in Edit Profile, exactly as selecting that
    /// profile would. Internal so a headless WPF test can drive the post-save apply (the modal
    /// Edit dialog itself cannot run in a test).
    /// </summary>
    internal void ApplyEditedProfileAddress(string url)
    {
        if (_player is not null) return;
        var playable = YouTubeUrlHelper.TryParse(url, out var target) &&
            PopoutLaunchPolicy.IsLaunchableTarget(target);
        NavigateInternal(url, playable ? target : null);
    }

    /// <summary>False when settings.json cannot be written; then the profile stays.</summary>
    internal bool DeleteProfile(Profile profile) => ChangeProfiles("Profile deleted.", () =>
    {
        ForgetPopoutOwner(profile.Name);
        ProfileService.Remove(_settings, profile.Name);
        ProfileAccentService.ClearActiveProfileIfMatches(_settings, profile.Name);
    });

    // --- Privacy actions: Settings window (spec 19) ---

    /// <summary>
    /// Whether Clear browser data can run right now (live core, no prior clear in flight, and no
    /// Popout launch or return in flight).
    /// </summary>
    internal bool CanClearBrowserData => ClearBrowserDataRefusal(TryGetSourceCore()) is null;

    internal bool BrowserDataClearInProgressForTests => _browserDataClearCoordinator.IsRunning;
    internal string? ClearBrowserDataRefusalForTests => ClearBrowserDataRefusal(TryGetSourceCore());
    internal string? ClearBrowserDataUnavailableHintForTests => ClearBrowserDataUnavailableHint;
    internal void AttachSettingsDialogForTests(SettingsWindow? dialog) => _settingsDialog = dialog;

    /// <summary>
    /// Why Clear browser data cannot start now, or null when it can. Evaluated again at execution
    /// time because the Settings dialog's enabled state can be stale by the time it returns. Settings
    /// stays usable while a launch awaits page reads, and a launch or return still in flight would
    /// create or close the Popout after the clear started (spec 19: the Popout leaves first).
    /// </summary>
    private string? ClearBrowserDataRefusal(CoreWebView2? core)
    {
        if (_browserDataClearCoordinator.IsRunning) return PrivacyService.ClearAlreadyRunning;
        if (_popoutInProgress) return PrivacyService.ClearPopoutBusy;
        if (!_browserReady || core is null) return PrivacyService.ClearBrowserNotReady;
        return null;
    }

    /// <summary>Tooltip reason for a disabled Clear button beyond browser readiness, or null.</summary>
    private string? ClearBrowserDataUnavailableHint =>
        _browserDataClearCoordinator.IsRunning ? PrivacyService.ClearAlreadyRunningHint
        : _popoutInProgress ? PrivacyService.ClearPopoutBusyHint
        : null;

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings(this);

    private void Player_SettingsRequested(object? sender, EventArgs e) =>
        OpenSettings(sender as Window ?? this);

    // Opens the real modal Settings transaction from a headless WPF test (the dialog interaction is
    // queued on the dispatcher before the call, as the off-screen review tool does).
    internal void OpenSettingsForTests(Window owner) => OpenSettings(owner);

    private void OpenSettings(Window owner)
    {
        if (_privacyActionInProgress) return;

        if (_settingsDialog is not null)
        {
            PrepareExistingSettingsDialog(_settingsDialog, owner);
            WindowPlacementService.Activate(_settingsDialog);
            return;
        }

        var browserReadyForClear = _browserReady && Browser.CoreWebView2 is not null;
        var dialog = new SettingsWindow(
            isBrowserReady: browserReadyForClear,
            clearBrowserDataUnavailableHint: ClearBrowserDataUnavailableHint,
            themeId: _settings.Theme.ThemeId,
            accentColor: ResolvedAccentColor,
            fadeDelayPreset: _settings.Theme.FadeDelayPreset,
            activeOpacityOverride: _settings.Theme.ActiveWindowOpacity,
            idleOpacityOverride: _settings.Theme.IdleWindowOpacity,
            stripAutoHideOverride: _settings.Theme.StripAutoHide,
            cornerStyle: EffectiveCornerStyle,
            accentEditContext: AccentEditContext,
            accentIntensity: EffectiveAccentIntensity,
            accentFollowsThemePreset: ProfileAccentService.AccentOverridingProfile(_settings) is null,
            focusedPresentation: _settings.Player.FocusedPresentation)
        {
            Owner = owner,
            // A Source-owned dialog still has to clear an already-pinned Popout, and vice versa.
            Topmost = owner.Topmost || Topmost || (_player?.Topmost ?? false),
        };
        _settingsDialog = dialog;
        // Live preview (spec 7.3 / docs/Theme_Preset_Differences.md): slider moves apply to the open popout immediately.
        // animate:false — the event fires per drag tick; restarting the 150ms fade each tick would
        // stair-step and churn animation timers. The drag itself is the animation.
        dialog.OpacityPreviewChanged += (constant, idle) =>
        {
            ApplySourceBarOpacity(constant);
            _player?.ApplyWindowOpacity(constant, idle, animate: false);
        };
        dialog.AccentPreviewChanged += QueueAccentPreview;
        dialog.AccentIntensityPreviewChanged += QueueAccentIntensityPreview;
        dialog.ThemePreviewChanged += () => PreviewTheme(dialog);

        bool accepted;
        try
        {
            accepted = dialog.ShowDialog() == true;
        }
        finally
        {
            _settingsDialog = null;
        }
        // Done keeps what was tried. A privacy action closes Settings too, and keeps none of it.
        var done = accepted && dialog.RequestedAction == PrivacyAction.None;
        // A final pointer update can still be waiting for the 33 ms coalescing tick when the user
        // clicks Apply. Commit that latest visual value before clearing the preview session; the
        // persisted writer below remains the source of truth for accepted settings.
        if (done) ApplyPendingAccentPreview();
        CancelQueuedAccentPreview();
        if (!done) RevertAppearancePreview();
        if (!accepted) return;

        switch (dialog.RequestedAction)
        {
            case PrivacyAction.ResetAppState:
                PerformResetAppState();
                break;
            case PrivacyAction.ClearBrowserData:
                _ = PerformClearBrowserDataAsync();
                break;
            default:
                if (dialog.AppearanceChanged &&
                    !ApplyPlayerPreferences(dialog.ThemeId, dialog.AccentColor, dialog.FadeDelayPreset,
                        dialog.FocusedPresentation,
                        dialog.ActiveOpacityOverride, dialog.IdleOpacityOverride, dialog.StripAutoHideOverride,
                        dialog.CornerStyle, dialog.AccentIntensity))
                {
                    SayNotSaved(owner, SettingsService.NotWrittenYet);
                }
                break;
        }
    }

    private void PrepareExistingSettingsDialog(SettingsWindow dialog, Window requester)
    {
        if (dialog.WindowState == WindowState.Minimized)
            SystemCommands.RestoreWindow(dialog);

        // ShowDialog keeps the first requester as Owner for the lifetime of the modal session.
        // Re-parenting a visible modal is unsafe; raising its topmost level is enough to keep a
        // repeat request from leaving Settings behind either pinned PiPlay window.
        dialog.Topmost = dialog.Topmost || requester.Topmost || Topmost || (_player?.Topmost ?? false);
    }

    internal void PerformResetAppState(Action<string, string>? say = null)
    {
        if (_privacyActionInProgress) return;
        say ??= (title, text) => Prompt.ShowInfo(this, title, text);
        _privacyActionInProgress = true;
        try
        {
            if (ApplyResetState()) say(PrivacyService.ResetDoneTitle, PrivacyService.ResetDoneBody);
            else say(PrivacyService.ResetActionLabel, PrivacyService.ResetFailed);
        }
        finally
        {
            _privacyActionInProgress = false;
            UpdateSourceCommandAvailability();   // it switched the Settings button off meanwhile
        }
    }

    /// <summary>
    /// Apply a reset to the live UI: defaults to settings.json, empty profile list, pin off.
    /// References no Browser/WebView2 member and queues no navigation, so the user stays signed in.
    /// Internal so a headless WPF test can prove it runs with a null CoreWebView2.
    /// False when settings.json cannot be written; then nothing is reset.
    /// </summary>
    internal bool ApplyResetState()
    {
        if (_settingsService.Reset() is not { } fresh) return false;
        _settings = fresh;
        ForgetWarnings();
        ApplyTopmost(false);
        ApplyAuto(false);
        ApplyThemeResources();
        ApplySourceAppearance();
        ApplySourceBarOpacity();
        ApplyOwnCornerMode();
        ApplyOpenPlayerAppearance();
        UpdateAutoDetector();   // Auto is off after reset → stop the detector
        RefreshProfiles();
        return true;
    }

    /// <summary>False when the preferences are in use but could not be written.</summary>
    internal bool ApplyPlayerPreferences(string themeId, string accentColor, string fadeDelayPreset,
        bool focusedPresentation,
        double? activeOpacityOverride, double? idleOpacityOverride, bool? stripAutoHideOverride,
        string cornerStyle = ThemeCatalog.DefaultCornerStyle,
        int? accentIntensity = null)
    {
        // The profile-aware writer routes the effective accent to the named Settings target;
        // behavior values are NULLABLE overrides — it keeps
        // nulls null so an accent-only apply leaves the user following preset defaults.
        ThemeSettingsWriter.Apply(_settings, themeId, accentColor, fadeDelayPreset,
            activeOpacityOverride, idleOpacityOverride, stripAutoHideOverride, cornerStyle, accentIntensity);
        _settings.Player.FocusedPresentation = focusedPresentation;

        // Restyle the theme-driven shell resources live (DynamicResource consumers re-resolve), then
        // restore the RESOLVED profile/global accent over that palette. Full theme application derives
        // from Theme.AccentColor and cannot know an active profile override by itself.
        ApplyThemeResources();
        ApplyAccentResourcesAndSource(ResolvedAccentColor);
        ApplySourceBarOpacity();
        ApplyOwnCornerMode();
        // Apply the open player's complete appearance once. Calling ApplyResolvedAccent above would
        // also send an accent-only player update, duplicating this accepted-Settings repaint.
        ApplyOpenPlayerAppearance();
        return Save(wait: true);
    }

    private string EffectiveAccentColor =>
        ThemePreferenceResolver.AccentColor(_settings.Theme);

    private Profile? ActiveProfile =>
        ProfileAccentService.ActiveProfile(_settings);

    internal string ResolvedAccentColor =>
        ProfileAccentService.ResolvedAccentColor(_settings, EffectiveAccentColor);

    /// <summary>
    /// Tells Settings that its accent picker is about to edit a profile's color, or null when it edits
    /// the app accent. The picker always edits whatever is painting the app — without this, a user
    /// editing "the app accent" while a colored profile is active would not know they were changing
    /// that profile.
    /// </summary>
    internal string? AccentEditContext =>
        ProfileAccentService.AccentOverridingProfile(_settings) is { } profile
            ? $"Editing the color for profile “{profile.Name}” — it is driving the app accent. "
              + "Deselect the profile to edit the default accent instead."
            : null;

    internal void LivePreviewAccent(string hex)
    {
        if (!ThemeCatalog.IsValidHex(hex)) return;
        ApplyAccentEverywhere(ThemeCatalog.NormalizeAccentColor(hex));
    }

    private void QueueAccentPreview(string hex)
    {
        if (!ThemeCatalog.IsValidHex(hex)) return;

        var normalized = ThemeCatalog.NormalizeAccentColor(hex);
        if (string.Equals(normalized, _pendingAccentPreview, StringComparison.OrdinalIgnoreCase)) return;
        if (_pendingAccentPreview is null
            && string.Equals(normalized, _lastAppliedAccentPreview, StringComparison.OrdinalIgnoreCase)) return;

        _pendingAccentPreview = normalized;
        if (!_accentPreviewTimer.IsEnabled) _accentPreviewTimer.Start();
    }

    /// <summary>Queue a live preview of how far the accent reaches (Settings' intensity slider).</summary>
    private void QueueAccentIntensityPreview(int intensity)
    {
        var normalized = ThemeCatalog.NormalizeAccentIntensity(intensity);
        if (normalized == _pendingAccentIntensityPreview) return;
        if (_pendingAccentIntensityPreview is null && normalized == _lastAppliedAccentIntensityPreview) return;

        _pendingAccentIntensityPreview = normalized;
        if (!_accentPreviewTimer.IsEnabled) _accentPreviewTimer.Start();
    }

    private void AccentPreviewTimer_Tick(object? sender, EventArgs e) => ApplyPendingAccentPreview();

    private void ApplyPendingAccentPreview()
    {
        _accentPreviewTimer.Stop();
        var accent = _pendingAccentPreview;
        var intensity = _pendingAccentIntensityPreview;
        _pendingAccentPreview = null;
        _pendingAccentIntensityPreview = null;
        if (accent is null && intensity is null) return;

        // The two channels paint the SAME derivation, so they must be applied as a pair: an
        // intensity-only move still has to repaint with the accent the user is currently previewing
        // (otherwise it would dedupe away as "accent unchanged" and the slider would look dead), and an
        // accent-only move has to keep the previewed reach.
        if (intensity is int i) _previewAccentIntensity = i;
        var target = accent ?? _lastAppliedAccentPreview ?? ResolvedAccentColor;

        if (string.Equals(target, _lastAppliedAccentPreview, StringComparison.OrdinalIgnoreCase)
            && _previewAccentIntensity == _lastAppliedAccentIntensityPreview)
        {
            return;   // this frame changed nothing that is painted
        }

        LivePreviewAccent(target);
        _lastAppliedAccentPreview = target;
        _lastAppliedAccentIntensityPreview = _previewAccentIntensity;
    }

    private void DropPendingAccentPreview()
    {
        _accentPreviewTimer.Stop();
        _pendingAccentPreview = null;
        _pendingAccentIntensityPreview = null;
    }

    private void CancelQueuedAccentPreview()
    {
        DropPendingAccentPreview();
        _lastAppliedAccentPreview = null;
        _lastAppliedAccentIntensityPreview = null;
        _previewAccentIntensity = null;   // stop overriding: rendering follows persisted settings again
        _previewThemeId = null;
    }

    private void ApplyResolvedAccent() => ApplyAccentEverywhere(ResolvedAccentColor);

    private void ApplyAccentEverywhere(string accentColor)
    {
        ApplyAccentResourcesAndSource(accentColor);
        _player?.ApplyAccent(accentColor);
    }

    private void ApplyAccentResourcesAndSource(string accentColor)
    {
        // Pass the intensity EXPLICITLY. ApplyAccentOnly defaults it to null (= the catalog default), so
        // omitting it here still compiles and still looks wired — while silently snapping a user who
        // chose 0 or 100 back to 50 on every profile switch, dialog cancel, and reset.
        ThemeResourceApplier.ApplyAccentOnly(Application.Current.Resources, accentColor,
            ThemeCatalog.PresetFor(_previewThemeId ?? _settings.Theme.ThemeId), EffectiveAccentIntensity);
        ApplySourceAppearance(accentColor);
    }

    /// <summary>
    /// How far the accent currently reaches: the live preview while Settings is open, otherwise the
    /// persisted preference. Every accent repaint reads this, so preview and persisted state can never
    /// disagree about what is on screen.
    /// </summary>
    private int EffectiveAccentIntensity =>
        _previewAccentIntensity ?? ThemeCatalog.NormalizeAccentIntensity(_settings.Theme.AccentIntensity);

    private void ApplyThemeResources()
    {
        ThemeResourceApplier.Apply(Application.Current.Resources, _settings.Theme);
        RefreshToolbarTier();
    }

    /// <summary>
    /// A theme change re-measures the header's fixed columns at the new density while the window keeps
    /// its width, so no SizeChanged follows and the tier chosen for the old density goes stale (the wider
    /// columns then run under the URL box). Re-pick for the width the header already has.
    /// </summary>
    private void RefreshToolbarTier()
    {
        if (SourceToolbar.ActualWidth > 0) ApplySourceToolbarLayout(SourceToolbar.ActualWidth);
    }

    private void PreviewTheme(SettingsWindow dialog)
    {
        // This paints the dialog's own values past the queue. A pick still waiting there would paint
        // over them, and the next pick is compared with what is showing.
        DropPendingAccentPreview();
        _lastAppliedAccentPreview = dialog.AccentColor;
        _lastAppliedAccentIntensityPreview = dialog.AccentIntensity;
        _previewThemeId = dialog.ThemeId;
        _previewAccentIntensity = dialog.AccentIntensity;
        var previewTheme = new ThemeSettings
        {
            ThemeId = dialog.ThemeId,
            AccentColor = dialog.AccentColor,
            AccentIntensity = dialog.AccentIntensity,
            CornerStyle = dialog.CornerStyle,
        };
        ThemeResourceApplier.Apply(Application.Current.Resources, previewTheme);
        RefreshToolbarTier();
        ApplySourceAppearance(dialog.AccentColor);
        ApplySourceBarOpacity(dialog.EffectiveActiveOpacity);

        var cornerMode = ThemeCatalog.DwmCornersFor(
            ThemeCatalog.PresetFor(dialog.ThemeId), dialog.CornerStyle);
        var popoutCornerRadius = ThemeCatalog.RadiiFor(
            ThemeCatalog.PresetFor(dialog.ThemeId), dialog.CornerStyle).PopoutFrame;
        ApplyOwnCornerMode(cornerMode);
        _player?.ApplyAppearance(dialog.AccentColor,
            ThemeCatalog.FadeDelayMillisecondsForPreset(dialog.FadeDelayPreset), dialog.StripAutoHide);
        _player?.ApplyWindowOpacity(dialog.EffectiveActiveOpacity, dialog.IdleWindowOpacity, animate: false);
        _player?.ApplyCornerAppearance(cornerMode, popoutCornerRadius);
    }

    private void RevertAppearancePreview()
    {
        // Dismissed without applying: undo the complete preview transaction, not just its accent.
        CancelQueuedAccentPreview();
        ApplyThemeResources();
        ApplyResolvedAccent();
        ApplySourceBarOpacity();
        ApplyOwnCornerMode();
        ApplyOpenPlayerAppearance();
    }

    private void ApplySourceBarOpacity() => ApplySourceBarOpacity(EffectiveActiveWindowOpacity);

    private void ApplySourceBarOpacity(double opacity) =>
        MainBarBackdrop.Opacity = WindowOpacityPolicy.Normalize(opacity);

    private int EffectiveFadeDelayMs =>
        ThemePreferenceResolver.FadeDelayMs(_settings.Theme);

    private bool EffectiveStripAutoHide =>
        ThemePreferenceResolver.StripAutoHide(_settings.Theme);

    private double EffectiveActiveWindowOpacity =>
        ThemePreferenceResolver.ActiveWindowOpacity(_settings.Theme);

    private double EffectiveIdleWindowOpacity =>
        ThemePreferenceResolver.IdleWindowOpacity(_settings.Theme);

    private string EffectiveCornerStyle =>
        ThemePreferenceResolver.CornerStyle(_settings.Theme);

    private DwmCornerMode EffectiveDwmCornerMode =>
        ThemePreferenceResolver.DwmCorners(_settings.Theme);

    private double EffectivePopoutCornerRadiusDip =>
        ThemePreferenceResolver.Radii(_settings.Theme).PopoutFrame;

    /// <summary>Apply the theme/override native corner preference to this window's own HWND.
    /// No-op before SourceInitialized (which applies the initial mode).</summary>
    private void ApplyOwnCornerMode() => ApplyOwnCornerMode(EffectiveDwmCornerMode);

    private void ApplyOwnCornerMode(DwmCornerMode cornerMode)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        WindowOpacityApplier.SetCornerMode(hwnd, cornerMode);
        WindowOpacityApplier.SetBorderColor(hwnd, suppress: true);   // Borderless: no Win11 DWM frame hairline
    }

    private void ApplyOpenPlayerAppearance()
    {
        ApplyOpenPlayerAppearance(ResolvedAccentColor);
    }

    private void ApplyOpenPlayerAppearance(string accentColor)
    {
        _player?.ApplyAppearance(accentColor, EffectiveFadeDelayMs, EffectiveStripAutoHide);
        _player?.ApplyWindowOpacity(EffectiveActiveWindowOpacity, EffectiveIdleWindowOpacity);
        _player?.ApplyCornerAppearance(EffectiveDwmCornerMode, EffectivePopoutCornerRadiusDip);
    }

    internal void ReplaceSettingsForTests(AppSettings settings)
    {
        _settings = settings;
        ApplyThemeResources();
        ApplySourceAppearance();   // refresh the imperative pin/hint accent from the injected settings
        ApplySourceBarOpacity();
        RefreshProfiles();
    }

    internal string ResolvedAccentColorForTests => ResolvedAccentColor;

    // The dismiss-without-apply / edit-cancel revert path (ShowDialog() != true), exposed so the
    // revert can be asserted without driving a modal dialog.
    internal void RevertPreviewedAccentForTests() => ApplyResolvedAccent();

    internal void QueueAccentPreviewForTests(string hex) => QueueAccentPreview(hex);
    internal void FlushAccentPreviewForTests() => ApplyPendingAccentPreview();
    internal bool HasPendingAccentPreviewForTests => _pendingAccentPreview is not null;

    internal void QueueAccentIntensityPreviewForTests(int intensity) => QueueAccentIntensityPreview(intensity);
    internal void CancelQueuedAccentPreviewForTests() => CancelQueuedAccentPreview();
    internal int EffectiveAccentIntensityForTests => EffectiveAccentIntensity;
    internal void PreviewThemeForTests(SettingsWindow dialog) => PreviewTheme(dialog);
    internal void RevertAppearancePreviewForTests() => RevertAppearancePreview();
    /// Lets the cancel-transaction guard observe the half of the revert that only an OPEN popout can
    /// show. Without a player attached, dropping ApplyOpenPlayerAppearance from the revert is invisible.
    private void SetPlayer(PlayerWindow? player)
    {
        if (_player is not null)
        {
            _player.StageTitleChanged -= SetPlaceholderTitle;
            _player.AddressChanged -= Player_AddressChanged;
            _player.ViewOrPinChanged -= Player_ViewOrPinChanged;
        }
        _player = player;
        SetPlaceholderTitle(null);
        ShowPlaceholderState();
        if (player is not null)
        {
            player.StageTitleChanged += SetPlaceholderTitle;
            player.AddressChanged += Player_AddressChanged;
            player.ViewOrPinChanged += Player_ViewOrPinChanged;
        }
        UpdateSourceCommandAvailability();
    }

    /// <summary>Take ownership of a new Popout and hear what it asks and reports.</summary>
    private void HostPlayer(PlayerWindow player)
    {
        SetPlayer(player);
        player.PlayerClosed += Player_OnClosed;
        player.SettingsRequested += Player_SettingsRequested;
        player.SaveProfileRequested += Player_SaveProfileRequested;
    }

    internal void HostPlayerForTests(PlayerWindow player) => HostPlayer(player);

    private void SetPlaceholderTitle(string? title)
    {
        PlaceholderTitleText.Text = title ?? string.Empty;
        PlaceholderTitleText.ToolTip = title;
        PlaceholderTitleText.Visibility = string.IsNullOrEmpty(title) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Player_ViewOrPinChanged(object? sender, EventArgs e) => ShowPlaceholderState();

    /// <summary>How the Popout shows the video: its view, and whether it stays on top.</summary>
    private void ShowPlaceholderState()
    {
        PlaceholderStateText.Text = _player is null
            ? string.Empty
            : (_player.Presentation == PopoutPresentation.Focused ? "Focused" : "Standard")
              + (_player.Topmost ? " · On top" : string.Empty);
        PlaceholderStateText.Visibility = _player is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void AttachPlayerForTests(PlayerWindow? player) => SetPlayer(player);
    internal void PrepareExistingSettingsDialogForTests(SettingsWindow dialog, Window requester) =>
        PrepareExistingSettingsDialog(dialog, requester);

    internal void SelectProfileForTests(string? name)
    {
        ProfileAccentService.SetActiveProfile(_settings, name is null ? null : ProfileService.Find(_settings, name));
        RefreshProfiles();
    }

    internal (string AccentColor, int FadeDelayMs, double ActiveWindowOpacity, double IdleWindowOpacity,
        bool StripAutoHide, string CornerStyle) EffectivePlayerPreferencesForTests =>
        (ResolvedAccentColor, EffectiveFadeDelayMs, EffectiveActiveWindowOpacity, EffectiveIdleWindowOpacity,
            EffectiveStripAutoHide, EffectiveCornerStyle);

    private async Task PerformClearBrowserDataAsync()
    {
        if (_privacyActionInProgress) return;

        Task? clearTask = null;
        Stopwatch? stopwatch = null;

        try
        {
            // Re-check readiness at execution time (the cached enabled state can be stale). This
            // lives INSIDE the try so a throw here (e.g. CoreWebView2 access during a WebView2
            // teardown) can never escape this fire-and-forget task unobserved.
            var core = Browser.CoreWebView2;
            if (ClearBrowserDataRefusal(core) is { } refusal)
            {
                Prompt.ShowInfo(this, PrivacyService.ClearResultTitle, refusal);
                return;
            }

            if (!_browserDataClearCoordinator.TryStart(
                    () => PrivacyService.ClearBrowserDataAsync(core), out clearTask))
            {
                Prompt.ShowInfo(this, PrivacyService.ClearResultTitle, PrivacyService.ClearAlreadyRunning);
                return;
            }

            BeginBrowserDataClearGates();

            // Single shared profile: closing the popout avoids it showing a logged-out surface.
            // _clearingBrowserData makes the popout's return handler skip driving source playback.
            if (_player is not null) { try { _player.Close(); } catch { /* ignore */ } }

            // Bound the wait (PrivacyService.ClearTimeout) so a hung clear can never wedge the
            // gear/privacy actions for the rest of the session. The clear runs on the SOURCE core,
            // which we keep alive, so its completion handler always fires (a closed WebView would
            // release it un-invoked). Time it so the bound can be retuned from real durations.
            stopwatch = Stopwatch.StartNew();
            using var timeoutCancellation = new CancellationTokenSource();
            var timeoutTask = Task.Delay(PrivacyService.ClearTimeout, timeoutCancellation.Token);
            var completedTask = await Task.WhenAny(clearTask, timeoutTask);
            if (BrowserDataClearCoordinator.DidForegroundWaitExpire(clearTask, completedTask))
            {
                // The status wait elapsed, not the clear. Retain the underlying task in the
                // coordinator and attach one operational observer for its late terminal state.
                Log.Warn("Clear browser data exceeded the timeout; it may still complete in the background.");
                _ = ObserveTimedOutBrowserDataClearAsync(clearTask, stopwatch);
                Prompt.ShowInfo(this, PrivacyService.ClearResultTitle, PrivacyService.ClearTimedOut);
                return;
            }

            timeoutCancellation.Cancel();
            await clearTask;   // propagate the operation's own terminal exception, including TimeoutException
            stopwatch.Stop();

            // Reflect the signed-out state; a nav hiccup must not mask a successful clear.
            try { NavigateInternal("https://www.youtube.com/"); }
            catch (Exception navEx) { Log.Error("Post-clear navigation failed.", navEx); }

            Log.Info($"Browser data cleared in {stopwatch.ElapsedMilliseconds} ms (user signed out).");
            Prompt.ShowInfo(this, PrivacyService.ClearDoneTitle, PrivacyService.ClearDoneBody);
        }
        catch (Exception ex)
        {
            Log.Error("Clear browser data failed.", ex);
            Prompt.ShowInfo(this, PrivacyService.ClearResultTitle, PrivacyService.ClearFailed);
        }
        finally
        {
            EndBrowserDataClearGates();
        }
    }

    /// <summary>
    /// Close the gates a running clear owns: Settings, Pop out, Source navigation/profile commands,
    /// Auto, return replay, and any in-flight launch's next checkpoint (spec 13.4 / 19).
    /// </summary>
    private void BeginBrowserDataClearGates()
    {
        _privacyActionInProgress = true;
        _clearingBrowserData = true;
        _pendingReturnReplay = null;
        if (_returnInProgress) CompleteReturnTransition();
        SettingsButton.IsEnabled = false;   // no second Settings window mid-await
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
    }

    private void EndBrowserDataClearGates()
    {
        _privacyActionInProgress = false;
        _clearingBrowserData = false;
        SettingsButton.IsEnabled = true;
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
    }

    internal void BeginBrowserDataClearGatesForTests() => BeginBrowserDataClearGates();
    internal void EndBrowserDataClearGatesForTests() => EndBrowserDataClearGates();
    internal bool TryStartBrowserDataClearForTests(Func<Task> operation) =>
        _browserDataClearCoordinator.TryStart(operation, out _);

    private async Task ObserveTimedOutBrowserDataClearAsync(Task clearTask, Stopwatch? stopwatch)
    {
        try
        {
            await clearTask.ConfigureAwait(false);
            stopwatch?.Stop();
            Log.Info($"Timed-out browser data clear completed in the background after " +
                     $"{stopwatch?.ElapsedMilliseconds ?? 0} ms (user signed out).");
        }
        catch (Exception ex)
        {
            stopwatch?.Stop();
            Log.Error($"Timed-out browser data clear failed after " +
                      $"{stopwatch?.ElapsedMilliseconds ?? 0} ms.", ex);
        }
        finally
        {
            // Settings may be open in its nested modal dispatcher while the background task ends.
            // Refresh that live dialog so Clear becomes retryable immediately after success/fault.
            try { _ = Dispatcher.BeginInvoke(new Action(RefreshClearBrowserDataAvailability)); }
            catch { /* app shutdown owns the remaining lifetime */ }
        }
    }

    private void RefreshClearBrowserDataAvailability()
    {
        if (_settingsDialog is null) return;

        var browserReady = _browserReady && TryGetSourceCore() is not null;
        _settingsDialog.SetClearBrowserDataAvailability(browserReady, ClearBrowserDataUnavailableHint);
    }

    /// <summary>
    /// The live Source core, or null when there is none. The WebView2 control throws from this
    /// getter after a browser-process crash, and callers here only need to know it is gone.
    /// </summary>
    private CoreWebView2? TryGetSourceCore()
    {
        try { return Browser.CoreWebView2; }
        catch { return null; }
    }

    /// <summary>Test-only: the navigation queued while the browser was not ready (null = none).</summary>
    internal string? PendingUrlForTests => _pendingUrl;

    // --- Video Popout lifecycle (spec 13) ---

    private async void PopOutButton_Click(object sender, RoutedEventArgs e)
    {
        if (_player is not null) await BringVideoBackAsync();
        else await StartVideoPopoutAsync();
    }

    private void ShowPopoutButton_Click(object sender, RoutedEventArgs e) => ActivateExistingPlayer();

    private void PlaceholderShowPopoutButton_Click(object sender, RoutedEventArgs e) => ActivateExistingPlayer();

    private async void PlaceholderBringBackButton_Click(object sender, RoutedEventArgs e) =>
        await BringVideoBackAsync();

    // Tests keep the windows of a launch off the screen; the app shows them.
    internal Action<PlayerWindow> ShowPopout { get; set; } = popout => popout.Show();
    internal Action<Window, string> SayNotPoppedOut { get; set; } = (owner, why) =>
        Prompt.ShowInfo(owner, "Pop out video", why);

    private bool CanStartVideoPopout =>
        _browserReady && !_popoutInProgress && !_returnInProgress && _player is null &&
        IsSourceWindowCurrent;

    private async Task StartVideoPopoutAsync(YouTubeTarget? resolvedTarget = null)
    {
        // Guards (spec 13.4): browser ready, no popout in flight, single player (ADR-0005).
        if (!CanStartVideoPopout) return;
        // Read the core before entering the launch: a crashed browser throws from the getter, and
        // outside the try that left the in-flight flag set, refusing Pop out and Clear for good.
        if (TryGetSourceCore() is not { } core) return;

        SetPopoutInProgress(true);
        PlayerState? launchState = null;

        try
        {
            // 1) Read source state; capture timestamp + was-playing + volume/mute/rate BEFORE
            // suppressing (spec 14). The settings are the return fallback if the popout never
            // reports live state, so suppression's mute is always undone on return (Q-1).
            launchState = await ReadSourceStateAsync(core, _lateSeek);
            ThrowIfPopoutLaunchOvertaken(core);
            if (_lateSeek is { } late) launchState = late.Correct(launchState);
            _sourceWasPlayingAtPopout = launchState is { Paused: false };
            _sourceVolumeAtPopout = launchState?.Volume;
            _sourceMutedAtPopout = launchState?.Muted;

            // 2) Resolve the currently visible Source video first; canonical is only a fallback for
            // pages whose address does not expose a playable target.
            //
            // A caller-supplied identity (Auto) is carried, not re-resolved, so a stale canonical cannot
            // substitute another video. But Auto captured it BEFORE its own DOM read, and the Source can
            // have SPA-advanced during that await. Abandon rather than pop a video the Source has already
            // left: the next tick re-evaluates whatever is actually on screen.
            if (resolvedTarget is not null
                && !PopoutTargetResolver.CapturedTargetStillMatchesSource(resolvedTarget, core.Source))
            {
                Log.Info("Auto: the Source moved to another video while detecting playback; abandoning this launch.");
                return;
            }

            var target = resolvedTarget ?? await ResolvePopoutTargetAsync(core, launchState?.VideoId);
            ThrowIfPopoutLaunchOvertaken(core);
            if (target is null || !PopoutLaunchPolicy.IsLaunchableTarget(target))
            {
                SayNotPoppedOut(this, "Open a YouTube video or playlist first, then press Pop out video.");
                return;
            }

            // 2a) Spec 13.1: a playlist-only launch starts the page's first playable item.
            // YouTube has no videoless "start playlist" watch URL (playlist?list= is a static browse
            // page and playnext=1 is dead), so resolve the first item off the page the Source is
            // already showing. Best-effort (Q-3): when the read fails, the popout degrades to the
            // playlist page itself — spec 13.1 covers that.
            if (target.IsPlaylistOnly && string.IsNullOrEmpty(target.VideoId))
            {
                var playlist = target;
                var item = await PopoutTargetResolver.ReadFirstPlaylistTargetAsync(playlist,
                    () => YouTubeDomBridge.ReadFirstPlaylistItemUrlAsync(core),
                    () => IsSourceWindowCurrent &&
                        PopoutTargetResolver.CapturedTargetStillMatchesSource(playlist, core.Source));
                ThrowIfPopoutLaunchOvertaken(core);
                if (item is null) return;
                target = item;
            }

            // A playlist page shows no video the popout took over: a first-item id resolved above is
            // the popout's launch plan, not the Source's video — never same-video-seek the Source
            // with it, and treat any video the popout returns as new context to navigate to.
            _popoutSourceVideoId = target.IsPlaylistOnly ? null : target.VideoId;
            _sourcePlaybackRateAtPopout = launchState?.VideoId is { } id && id == _popoutSourceVideoId ? launchState.PlaybackRate : null;
            _popoutSourcePlaylistId = target.PlaylistId;
            _popoutSourcePlaylistIndex = target.PlaylistIndex;
            _popoutLaunchedWithoutVideo = target.IsPlaylistOnly || string.IsNullOrEmpty(target.VideoId);
            _sourceWasPlayingAtPopout = PopoutTargetResolver.IsPlaying(target, launchState);

            // 2b) Resolve the effective presentation (spec 10); playback is always the Normal
            // watch page (ADR-0010).
            var presentation = PopoutPresentationPolicy.ResolveEffectivePresentation(
                ResolveActiveProfilePresentation(target.VideoId, target.PlaylistId), _settings.Player.FocusedPresentation);
            var launchSeconds = PopoutTargetResolver.ResolveLaunchSeconds(target, launchState);
            target.StartSeconds = launchSeconds;
            var popoutUrl = YouTubeUrlHelper.BuildWatchUrl(target, launchSeconds);

            // 3) Pause the source and show the placeholder (Q-1: no duplicate audio). A non-null
            // FallbackReason (mix/radio drop) rides along as the placeholder note (Q-6) — it was
            // previously log-only, invisible to the user.
            StartSourceSuppressionGuard();
            try
            {
                if (PopoutLaunchPolicy.RequiresAcknowledgedSuppression(target))
                {
                    var attempts = await PopoutLaunchPolicy.RequireAcknowledgedSourceSuppressionAsync(
                        () => YouTubeDomBridge.SuppressPlaybackAsync(core, forPopout: true), () => IsPopoutLaunchCurrent(core));
                    if (attempts > 1) Log.Info($"The Source took {attempts} attempts to go silent.");
                }
                else if (!await YouTubeDomBridge.SuppressPlaybackAsync(core, forPopout: true))
                {
                    // Playlist page: no video element is guaranteed, so "no video found" is a
                    // legitimate outcome here, not a failed ownership transfer — a launch that owns
                    // no playback must not abort. A playing miniplayer, when present, was still
                    // found and suppressed by the same script above.
                    Log.Info("Playlist-only popout: no source playback to suppress.");
                }
            }
            catch
            {
                // Keep Auto from reopening this one failure every 250 ms, but do not claim the
                // video was successfully handled. A manual retry remains available; Source
                // navigation clears this failure latch for the next video.
                _autoSuppressionFailedVideoId = target.VideoId;
                throw;
            }
            ThrowIfPopoutLaunchOvertaken(core);

            // Auto de-dup is committed only after playback ownership really transferred.
            _autoSuppressionFailedVideoId = null;
            _autoLastHandledVideoId = target.VideoId;
            ShowSourcePlaceholder(true, target.FallbackReason);

            // 4) Create the single Popout Player on the shared environment, in the resolved presentation.
            var env = App.SharedWebViewEnvironment.Environment
                      ?? await App.SharedWebViewEnvironment.EnsureCreatedAsync();
            // Last checkpoint: nothing awaits from here through Show(), so a clear or shutdown
            // cannot land between creating the Popout and registering it as _player.
            ThrowIfPopoutLaunchOvertaken(core);

            // The target's StartSeconds was normalized before URL construction: ordinary videos
            // keep the live/fallback timestamp, while a playlist-only first item starts at zero.
            var (popoutTopmost, popoutPlacement) = ResolveLaunchWindow(target.VideoId, target.PlaylistId);
            var player = new PlayerWindow(env, popoutUrl, popoutTopmost,
                popoutPlacement, PlayerWindow.DefaultWidth, PlayerWindow.DefaultHeight,
                ResolvedAccentColor,
                EffectiveFadeDelayMs, target,
                EffectiveActiveWindowOpacity, EffectiveIdleWindowOpacity,
                EffectiveStripAutoHide, EffectiveDwmCornerMode, EffectivePopoutCornerRadiusDip,
                nudgePlayOnInitialPause: _sourceWasPlayingAtPopout || _popoutLaunchedWithoutVideo,
                presentation: presentation);
            HostPlayer(player);
            SuspendSourcePinForPopout();
            ShowPopout(player);
            ForgetLateSeek();   // the Popout has it now; a launch that failed leaves it waiting
            _musicAliasAtLaunch = launchState?.VideoId == target.VideoId ? launchState?.InPlayer : null;
            ListenInSource(core);

            if (target.FallbackReason is not null) Log.Info($"Popout fallback: {target.FallbackReason}");
            Log.Info($"Video Popout started at t={launchSeconds?.ToString() ?? "0"}s, " +
                      $"wasPlaying={_sourceWasPlayingAtPopout}, presentation={presentation}.");
        }
        catch (Exception ex)
        {
            // Re-check after the rollback's page calls: a close that lands during them must not
            // get an owned prompt on a closing window.
            if (await RollBackPopoutLaunchAsync(core, launchState, ex) && IsPopoutLaunchCurrent(core))
                SayNotPoppedOut(this, "PiPlay couldn't pop out this video. It stayed in the main window.");
        }
        finally
        {
            SetPopoutInProgress(false);   // covers both outcomes: player created or rolled back
        }
    }

    /// <summary>
    /// Enter/leave a launch or return transfer. An open Settings dialog follows it, because Clear
    /// browser data is refused while a transfer is in flight.
    /// </summary>
    private void SetPopoutInProgress(bool inProgress)
    {
        _popoutInProgress = inProgress;
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
        RefreshClearBrowserDataAvailability();
    }

    /// <summary>
    /// Whether a launch that captured <paramref name="launchCore"/> still owns the Source (spec
    /// 13.4). The entry gate runs once, but each page read can take the full DOM execution bound
    /// while Settings, Close, and the dispatcher stay live; Clear browser data, shutdown, or a
    /// replaced/crashed Source core during that window must end the launch.
    /// </summary>
    /// <summary>
    /// Lifecycle guard shared by every Source-side await: false once the window begins closing or
    /// browser data is being cleared — either one ends all outstanding Source work.
    /// </summary>
    private bool IsSourceWindowCurrent => !_clearingBrowserData && !_mainWindowClosing;

    private bool IsPopoutLaunchCurrent(CoreWebView2? launchCore) =>
        IsSourceWindowCurrent && ReferenceEquals(TryGetSourceCore(), launchCore);

    /// <summary>Route an overtaken launch into the rollback path (spec 13.5).</summary>
    private void ThrowIfPopoutLaunchOvertaken(CoreWebView2? launchCore)
    {
        if (!IsPopoutLaunchCurrent(launchCore))
            throw new OperationCanceledException("The Video Popout launch no longer owns the Source.");
    }

    /// <summary>
    /// Failure after pause (spec 13.5): restore the Source and resume it if it had been playing.
    /// Returns whether the failure should be reported. A launch overtaken by Clear browser data,
    /// shutdown, or a replaced Source core rolls back silently and leaves that page alone: it is
    /// being wiped, torn down, or is no longer the Source.
    /// </summary>
    private async Task<bool> RollBackPopoutLaunchAsync(CoreWebView2? core, PlayerState? launchState, Exception ex)
    {
        var overtaken = !IsPopoutLaunchCurrent(core);
        if (overtaken)
            Log.Info("Video Popout launch abandoned: Clear browser data, shutdown, or a Source browser change overtook it.");
        else
            Log.Error("Video Popout failed; restoring source.", ex);

        StopSourceSuppressionGuard();
        ShowSourcePlaceholder(false);
        if (_player is not null)
        {
            var failedPlayer = _player;
            SetPlayer(null);
            failedPlayer.PlayerClosed -= Player_OnClosed;
            failedPlayer.SettingsRequested -= Player_SettingsRequested;
            failedPlayer.SaveProfileRequested -= Player_SaveProfileRequested;
            try { failedPlayer.Close(); } catch { /* ignore */ }
        }
        RestoreSourcePinAfterPopout();
        RestoreSourceAfterReturn();
        if (overtaken) return false;

        if (core is not null)
        {
            await YouTubeDomBridge.ApplySoundAsync(core, launchState?.Volume, launchState?.Muted);
            if (!IsPopoutLaunchCurrent(core)) return false;
            if (_sourceWasPlayingAtPopout) await YouTubeDomBridge.PlayAsync(core);
        }
        return true;
    }

    // Launch seams (WPF lane): hold a launch "mid-await" without WebView2 so a clear or shutdown can
    // land on it, then drive the same checkpoint and rollback StartVideoPopoutAsync uses.
    internal CoreWebView2? BeginPopoutLaunchForTests()
    {
        SetPopoutInProgress(true);
        return TryGetSourceCore();
    }

    internal void CompletePopoutLaunchForTests() => SetPopoutInProgress(false);
    internal Task StartVideoPopoutForTests() => StartVideoPopoutAsync();
    internal bool IsPopoutLaunchCurrentForTests(CoreWebView2? launchCore) => IsPopoutLaunchCurrent(launchCore);
    internal Task<bool> RollBackPopoutLaunchForTests(CoreWebView2? launchCore) =>
        RollBackPopoutLaunchAsync(launchCore, launchState: null, new InvalidOperationException("Test launch failure."));
    internal bool HasPlayerForTests => _player is not null;

    /// <summary>
    /// Show/focus the existing popout (ADR-0005 activate-existing rule). RestoreWindow first:
    /// Activate() alone does not un-minimize, and restoring (not forcing Normal) keeps a
    /// maximized popout maximized.
    /// </summary>
    private void ActivateExistingPlayer()
    {
        if (_player is null) return;
        if (_player.WindowState == WindowState.Minimized)
            System.Windows.SystemCommands.RestoreWindow(_player);
        WindowPlacementService.Activate(_player);
    }

    private async Task BringVideoBackAsync()
    {
        if (_player is null || _popoutInProgress) return;

        SetPopoutInProgress(true);
        try
        {
            var player = _player;
            await player.CaptureReturnStateNowAsync();
            player.Close();
        }
        catch (Exception ex)
        {
            Log.Error("Bring video back failed; focusing the existing popout instead.", ex);
            ActivateExistingPlayer();
        }
        finally
        {
            SetPopoutInProgress(false);
        }
    }

    /// <summary>
    /// Reflect the single-player lifecycle on the primary action (Q-6): while a popout is open the
    /// button returns playback instead of implying a second popout will open. Label, tooltip, and
    /// UIA name flip together so the accessible name never lies (spec 20).
    /// </summary>
    private enum PopoutActionState
    {
        Ready,
        Launching,
        Open,
        Returning,
    }

    private void UpdatePopoutActionState()
    {
        var state = _returnInProgress
            ? PopoutActionState.Returning
            : _player is not null
                ? PopoutActionState.Open
                : _popoutInProgress ? PopoutActionState.Launching : PopoutActionState.Ready;
        ApplyPopoutActionState(state);
    }

    internal void ApplyPopoutActionState(bool hasPlayer)
        => ApplyPopoutActionState(hasPlayer ? PopoutActionState.Open : PopoutActionState.Ready);

    // A core rebuilt after a crash shows no page yet, whatever the last one reported.
    private bool SourcePageHasVideo =>
        PopoutTargetResolver.HasVideo(TryGetSourceCore()?.Source ?? _sourceAddress);

    private void ApplyPopoutActionState(PopoutActionState state)
    {
        var hasVideo = state == PopoutActionState.Ready && SourcePageHasVideo;
        var label = state switch
        {
            PopoutActionState.Open => "Bring video back",
            PopoutActionState.Returning => "Returning video...",
            PopoutActionState.Launching => "Popping out...",
            _ => "Pop out video",
        };
        // The label and the Show Popout button take header width, and no resize follows.
        var refit = PopOutButtonText.Text != label;
        PopOutButtonIcon.Text = state is PopoutActionState.Ready or PopoutActionState.Launching ? GlyphPopOut : GlyphBringBack;
        PopOutButtonText.Text = label;
        System.Windows.Automation.AutomationProperties.SetName(PopOutButton, label);
        PopOutButton.ToolTip = state switch
        {
            PopoutActionState.Open => "Return playback to the Source Window",
            PopoutActionState.Returning => "Returning playback to the Source Window",
            PopoutActionState.Launching => "The Popout opens",
            _ => hasVideo ? "Pop out the current video" : "Open a video first",
        };
        // KeyboardPlace can bring the keyboard back to the toolbar button after the transfer.
        // The card and Show Popout disappear, so they cannot get it back themselves.
        if ((state == PopoutActionState.Returning || _popoutInProgress) &&
            (SourcePlaceholder.IsKeyboardFocusWithin || ShowPopoutButton.IsKeyboardFocused))
            PopOutButton.Focus();

        PopOutButton.IsEnabled = state switch
        {
            PopoutActionState.Open => !_popoutInProgress && IsSourceWindowCurrent,
            PopoutActionState.Returning or PopoutActionState.Launching => false,
            _ => CanStartVideoPopout && hasVideo,
        };

        var playerCanActivate = state == PopoutActionState.Open && !_popoutInProgress &&
                                !_clearingBrowserData && _player is not null;
        ShowPopoutButton.Visibility = state == PopoutActionState.Open
            ? Visibility.Visible
            : Visibility.Collapsed;
        ShowPopoutButton.IsEnabled = playerCanActivate;
        PlaceholderShowPopoutButton.IsEnabled = playerCanActivate;
        PlaceholderBringBackButton.IsEnabled = playerCanActivate;
        if (refit) RefreshToolbarTier();
    }

    // --- Where the Popout's pin and place come from, and go back to (spec 17) ---

    /// <summary>Pin and place for a new Popout, remembering which profile they came from.</summary>
    internal (bool Topmost, PlacementData? Placement) ResolveLaunchWindow(string? videoId, string? playlistId)
    {
        var active = ActiveProfile;
        _popoutOrigin = PopoutOrigin.From(
            ProfileService.MatchesTarget(active, videoId, playlistId) ? active : null);
        return ProfileService.ResolveLaunchOverrides(active, videoId, _settings.Player, playlistId);
    }

    /// <summary>
    /// Another profile takes the open Popout over. The previous owner gets its window back first, then
    /// pin and place resolve as for a fresh launch. The place is null when the Popout should not move:
    /// it moves to a profile's own window, or back to the default one when it was in a profile's. Moving
    /// it between two profiles without their own would only undo what the user did by hand, Expand
    /// included.
    /// </summary>
    private (bool Topmost, PlacementData? Placement) HandPopoutTo(Profile profile, YouTubeTarget target)
    {
        var sameOwner = _popoutOrigin.Is(profile.Name);
        var leavesOwnWindow = _popoutOrigin.OwnWindow;
        StoreOpenPlayerWindow();

        _popoutOrigin = PopoutOrigin.From(profile);
        var (topmost, placement) = ProfileService.ResolveLaunchOverrides(
            profile, target.VideoId, _settings.Player, target.PlaylistId);
        // The owner opened again stays where it is, unless it has dropped its own window meanwhile.
        var moves = profile.Bounds is null ? leavesOwnWindow : !sameOwner;
        return (topmost, moves ? placement : null);
    }

    private void StoreOpenPlayerWindow()
    {
        if (_player is null) return;
        ProfileService.StorePopoutWindow(_settings, _popoutOrigin, _player.Topmost, CaptureOpenPopoutPlace());
    }

    private PlacementData? CaptureOpenPopoutPlace() =>
        _player is null ? null
        : CapturePopoutPlaceForTests is { } capture ? capture()
        : PlacementMath.ForNextLaunch(WindowPlacementService.TryCapture(_player));

    // Reading a place needs a window handle and moving one shows the window, so the WPF lane stands in
    // for both.
    internal Func<PlacementData?>? CapturePopoutPlaceForTests { get; set; }
    internal PlacementData? LastPopoutMoveForTests { get; private set; }

    /// <summary>Call before the profile goes away, so a later one with its name inherits nothing.</summary>
    private void ForgetPopoutOwner(string name)
    {
        if (_popoutOrigin.Is(name)) _popoutOrigin = _popoutOrigin with { Profile = null };
    }

    /// <summary>Target-scoped profile override for the independent Popout presentation field.</summary>
    private string? ResolveActiveProfilePresentation(string? targetVideoId, string? targetPlaylistId = null)
    {
        if (ActiveProfile is not { } profile) return null;
        if (!ProfileService.MatchesTarget(profile, targetVideoId, targetPlaylistId)) return null;
        return PopoutPresentationPolicy.NormalizeProfilePresentation(profile.Presentation);
    }

    private static async Task<YouTubeTarget?> ResolvePopoutTargetAsync(CoreWebView2 core, string? loadedVideoId)
    {
        var canonical = await YouTubeDomBridge.ReadCanonicalUrlAsync(core);
        return PopoutTargetResolver.Resolve(core.Source, loadedVideoId, canonical);
    }

    internal void ShowSourcePlaceholder(bool visible, string? note = null)
    {
        // Tier-1 placeholder (spec 13.3): hide the source WebView, show the accent-derived
        // near-black letterbox panel.
        Browser.Visibility = visible ? Visibility.Hidden : Visibility.Visible;
        SourcePlaceholder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        // A launch that failed before the card came up takes it down again. That changes nothing here,
        // and must not wipe what is being typed.
        if (_sourceNavigationSuspended != visible)
        {
            _sourceNavigationSuspended = visible;
            ShowAddressInBox();
            HideSourceNotice();
        }
        UpdateSourceCommandAvailability();

        // Optional non-blocking note (Q-6), e.g. the mix/radio fallback reason. Cleared with the
        // placeholder so a stale note can't survive into the next popout.
        PlaceholderNoteText.Text = note ?? string.Empty;
        PlaceholderNoteText.Visibility =
            visible && !string.IsNullOrEmpty(note) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginReturnTransition()
    {
        _returnInProgress = true;
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
    }

    private void CompleteReturnTransition()
    {
        _returnInProgress = false;
        UpdatePopoutActionState();
        UpdateSourceCommandAvailability();
    }

    private void RestoreSourceAfterReturn()
    {
        if (_mainWindowClosing) return;

        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this);
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        }

        Activate();

        // Activate can be denied by Windows foreground rules. A brief topmost pulse raises the
        // Source without changing its persisted Pin preference or its final z-order contract.
        var pinned = Topmost;
        Topmost = true;
        Topmost = pinned;
    }

    internal bool ReturnInProgressForTests => _returnInProgress;
    internal bool CanStartVideoPopoutForTests => CanStartVideoPopout;
    internal void BeginReturnForTests() => BeginReturnTransition();
    internal void CompleteReturnForTests() => CompleteReturnTransition();
    internal void RestoreSourceAfterReturnForTests() => RestoreSourceAfterReturn();

    internal void SetBrowserReadyForTests(bool ready)
    {
        _browserReady = ready;
        UpdatePopoutActionState();
    }

    /// <summary>
    /// Silence the Source for as long as the Popout has the video (Q-1). YouTube can start a video again
    /// that was paused before its first frame, and undoes a mute of the video itself. So the browser is
    /// muted as a whole, and the timer pauses such a video, up to a second later.
    /// </summary>
    private void StartSourceSuppressionGuard()
    {
        MuteSource(true);
        _sourceSuppressionTimer ??= CreateSourceSuppressionTimer();
        if (!_sourceSuppressionTimer.IsEnabled) _sourceSuppressionTimer.Start();
    }

    private System.Windows.Threading.DispatcherTimer CreateSourceSuppressionTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += SourceSuppressionTimer_Tick;
        return timer;
    }

    private void StopSourceSuppressionGuard()
    {
        _sourceSuppressionTimer?.Stop();
        _sourceSuppressionTickInProgress = false;
        MuteSource(false);
    }

    /// <summary>Mutes everything the Source plays. The page can neither see nor change this.</summary>
    private void MuteSource(bool muted)
    {
        try
        {
            if (TryGetSourceCore() is { } core) core.IsMuted = muted;
        }
        catch (Exception ex)
        {
            Log.Error($"The Source's sound could not be switched {(muted ? "off" : "on")}.", ex);
        }
    }

    internal void StartSourceSuppressionGuardForTests() => StartSourceSuppressionGuard();

    private async void SourceSuppressionTimer_Tick(object? sender, EventArgs e)
    {
        if (_sourceSuppressionTickInProgress) return;
        if (_player is null || !IsSourceWindowCurrent || TryGetSourceCore() is not { } core) return;

        _sourceSuppressionTickInProgress = true;
        try
        {
            await YouTubeDomBridge.SuppressPlaybackAsync(core);
        }
        finally
        {
            _sourceSuppressionTickInProgress = false;
        }
    }

    private async void Player_OnClosed(object? sender, PlayerReturnState state)
    {
        try
        {
            SetPlayer(null);

            // Persist Popout Player window state. The Fade toggle is session-only by design:
            // nothing persists it, so a session-only FadeToggle click never strands future
            // launches with a permanently pinned top bar.
            ProfileService.StorePopoutWindow(_settings, _popoutOrigin, state.Topmost, state.Placement);
            _popoutOrigin = default;

            // Placement/settings must survive even if source scripting fails.
            SaveSettings();

            // The popout no longer owns playback, so stop re-asserting the source suppression —
            // including on shutdown, which returns below.
            StopSourceSuppressionGuard();

            if (_mainWindowClosing)
            {
                Log.Info("Captured Video Popout state during app shutdown.");
                return;
            }

            // Return to the source (spec 14). LastKnownSeconds is nullable; 0 is a valid timestamp.
            // ApplyReturnActionAsync self-skips while Clear browser data is wiping the session.
            BeginReturnTransition();
            ShowSourcePlaceholder(false);
            RestoreSourcePinAfterPopout();
            RestoreSourceAfterReturn();
            await ApplyReturnActionAsync(state);

            if (_pendingReturnReplay is null) CompleteReturnTransition();

            SaveSettings();
            Log.Info(_mainWindowClosing ? "Popout Player closed during app shutdown." : "Returned from Video Popout.");
        }
        catch (Exception ex)
        {
            StopSourceSuppressionGuard();
            _pendingReturnReplay = null;
            if (!_mainWindowClosing)
            {
                ShowSourcePlaceholder(false);
                RestoreSourcePinAfterPopout();
                RestoreSourceAfterReturn();
                CompleteReturnTransition();
            }
            Log.Error("Error returning from Video Popout.", ex);
            if (!_mainWindowClosing) SayNotAsInThePopout(null);
        }
    }

    /// <summary>
    /// The return decision of <see cref="Player_OnClosed"/> (spec 14), separate from the
    /// persistence half so the WPF lane can drive it without writing real settings. Skipped
    /// entirely while Clear browser data is wiping the session — the page is about to be
    /// cleared/navigated, so driving it would be wasted or race. Navigate needs no live core
    /// (<see cref="NavigateInternal"/> queues until the browser is ready); the script-driven
    /// cases do, and fall through silently without one.
    /// </summary>
    internal async Task ApplyReturnActionAsync(PlayerReturnState state)
    {
        if (_clearingBrowserData) return;
        var core = Browser.CoreWebView2;

        // Return (spec 14): resume from the popout's current paused state when known; otherwise
        // fall back to the older source-was-playing snapshot, unless the popout has moved on: a video
        // that was opened in it plays. 0 is a valid timestamp distinct from unknown. Decision lives in
        // ReturnPolicy.
        var wasPlaying = _sourceWasPlayingAtPopout ||
            (state.VideoId is not null && state.VideoId != _popoutSourceVideoId);
        var sourceVideo = _popoutSourceVideoId;
        var sourceList = _popoutSourcePlaylistId;
        var sourceIndex = _popoutSourcePlaylistIndex;
        var needsNavigation = _popoutLaunchedWithoutVideo;
        if (core?.Source is { } liveSource)
        {
            YouTubeUrlHelper.TryParse(liveSource, out var live);
            sourceVideo = live.VideoId;
            sourceList = live.PlaylistId;
            sourceIndex = live.PlaylistIndex;
            needsNavigation = sourceVideo is null;
        }
        var action = ReturnPolicy.Decide(state.LastKnownSeconds, wasPlaying,
            state.Paused, state.VideoId, sourceVideo, needsNavigation,
            state.PlaylistId, sourceList, state.PlaylistIndex, sourceIndex);
        LastReturnActionForTests = action;
        LastRestoreForTests = null;

        // Arm before any WebView script await: the Auto timer can run as soon as Player_OnClosed
        // clears _player. A seek/play return leaves the original Source video visible; a Navigate
        // return exposes the player's final video. Either way, return-resume is not a new Auto edge.
        var returnedSourceVideoId = action == ReturnAction.Navigate
            ? state.VideoId
            : sourceVideo ?? state.VideoId;
        if (!string.IsNullOrEmpty(returnedSourceVideoId))
            _autoLastHandledVideoId = returnedSourceVideoId;

        // Popout live value wins; else the pre-suppression launch value; else forced un-mute so
        // the source can never return silent after launch-time mute suppression (Q-1).
        var (volume, muted, rate) = ReturnPolicy.ResolveReturnSettings(
            state.Volume, state.Muted, state.PlaybackRate,
            _sourceVolumeAtPopout, _sourceMutedAtPopout, _sourcePlaybackRateAtPopout);
        switch (action)
        {
            case ReturnAction.Navigate:
                // The popout ended on a DIFFERENT video or list (recommendation click, playlist
                // auto-advance, a Mix started on this video, SPA navigation): bring the source
                // to where the user actually is. The timestamp rides the watch URL; Auto's
                // de-dup key updates FIRST so the returned video is not instantly re-popped.
                _pendingReturnReplay = CloneForReturnReplay(
                    state, wasPlaying,
                    _sourceVolumeAtPopout, _sourceMutedAtPopout, _sourcePlaybackRateAtPopout);
                NavigateInternal(YouTubeUrlHelper.BuildWatchUrl(
                    new YouTubeTarget { VideoId = state.VideoId, PlaylistId = state.PlaylistId, PlaylistIndex = state.PlaylistIndex },
                    state.LastKnownSeconds));
                break;
            default:
                bool? play = action switch
                {
                    ReturnAction.SeekAndPlay or ReturnAction.Play => true,
                    ReturnAction.Seek => false,
                    _ => null,
                };
                LastRestoreForTests = (state.LastKnownSeconds, play);
                if (core is not null)
                    await RestoreSourceAsync(core, returnedSourceVideoId, state.LastKnownSeconds, rate, play, (volume, muted));
                break;
        }
    }

    // Return seams: drive the navigate-vs-seek return decision
    // headlessly — the queued pending URL is the observable for the Navigate case.
    internal void SeedPopoutReturnForTests(
        string? sourceVideoId,
        bool sourceWasPlayingAtPopout = false,
        double? sourceVolumeAtPopout = null,
        bool? sourceMutedAtPopout = null,
        double? sourcePlaybackRateAtPopout = null,
        bool popoutLaunchedWithoutVideo = false,
        string? sourcePlaylistId = null)
    {
        _popoutSourceVideoId = sourceVideoId;
        _popoutSourcePlaylistId = sourcePlaylistId;
        _popoutLaunchedWithoutVideo = popoutLaunchedWithoutVideo;
        _sourceWasPlayingAtPopout = sourceWasPlayingAtPopout;
        _sourceVolumeAtPopout = sourceVolumeAtPopout;
        _sourceMutedAtPopout = sourceMutedAtPopout;
        _sourcePlaybackRateAtPopout = sourcePlaybackRateAtPopout;
        LastReturnActionForTests = null;
        LastRestoreForTests = null;
    }

    internal ReturnAction? LastReturnActionForTests { get; private set; }
    internal (int? Seconds, bool? Play)? LastRestoreForTests { get; private set; }
    internal string? AutoLastHandledVideoIdForTests => _autoLastHandledVideoId;
    internal PlayerReturnState? PendingReturnReplayForTests => _pendingReturnReplay;

    private static PlayerReturnState CloneForReturnReplay(
        PlayerReturnState state, bool sourceWasPlayingAtPopout,
        double? sourceVolumeAtPopout, bool? sourceMutedAtPopout, double? sourcePlaybackRateAtPopout)
    {
        var (volume, muted, rate) = ReturnPolicy.ResolveReturnSettings(
            state.Volume, state.Muted, state.PlaybackRate,
            sourceVolumeAtPopout, sourceMutedAtPopout, sourcePlaybackRateAtPopout);

        return new()
        {
            VideoId = state.VideoId,
            PlaylistId = state.PlaylistId,
            PlaylistIndex = state.PlaylistIndex,
            LastKnownSeconds = state.LastKnownSeconds,
            Paused = state.Paused ?? !sourceWasPlayingAtPopout,
            Volume = volume,
            Muted = muted,
            PlaybackRate = rate,
        };
    }

    // --- Single-instance activation (REQ-APP-01) ---

    public void ActivateFromSecondInstance(string? url)
    {
        // Un-minimize to the window's prior state (Normal or Maximized) rather than forcing Normal,
        // which would silently drop a maximized layout the user left (spec 16.4).
        // RestoreWindow remembers the pre-minimize state; the guard keeps it from un-maximizing.
        if (WindowState == WindowState.Minimized) System.Windows.SystemCommands.RestoreWindow(this);
        Show();
        WindowPlacementService.Activate(this);

        // Briefly assert topmost to pull to the foreground, then restore the real Pin state.
        var pinned = Topmost;
        Topmost = true;
        Topmost = pinned;

        if (!string.IsNullOrEmpty(url)) NavigateTo(url);
    }

    // --- Window chrome buttons ---

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        UpdateMaximizeAffordance();
    }

    private void UpdateMaximizeAffordance()
    {
        var maximized = WindowState == WindowState.Maximized;
        var margin = maximized ? default : new Thickness(0, 0, BorderlessResizeHitTestPolicy.ResizeBorderDip, 0);
        if (CaptionButtons.Margin != margin)
        {
            CaptionButtons.Margin = margin;
            RefreshToolbarTier();
        }
        var label = maximized ? "Restore" : "Maximize";
        MaximizeButton.Content = maximized ? GlyphRestore : GlyphMaximize;
        MaximizeButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, label);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        try
        {
            _mainWindowClosing = true;
            UpdatePopoutActionState();
            UpdateSourceCommandAvailability();
            _autoTimer?.Stop();
            CancelQueuedAccentPreview();
            StopSourceSuppressionGuard();
            // Close the Popout Player too (its handler captures/persists player state).
            if (_player is not null) { try { _player.Close(); } catch { /* ignore */ } }

            var placement = WindowPlacementService.TryCapture(this);
            if (placement is not null) _settings.MainWindow.Placement = placement;
            // Through the safe getter: after a browser-process exit the dead control throws here, and
            // that would skip the save below on the very close the recovery panel suggests.
            if (TryGetSourceCore() is { } closingCore) _settings.LastUrl = closingCore.Source;
            // While a popout owns the foreground, Source Topmost is temporarily false. Preserve the
            // user's saved Source Pin preference instead of persisting that transition detail.
            CaptureSourceTopmostPreferenceForClose();
            Save(wait: true);
        }
        catch (Exception ex)
        {
            Log.Error("Error saving settings on close.", ex);
        }
        finally
        {
            // WebView2 is IDisposable; explicit teardown makes the Source controller/renderer
            // ownership deterministic instead of waiting for process exit or finalization.
            try { Browser.Dispose(); } catch { /* best effort during window teardown */ }
        }
    }
}
