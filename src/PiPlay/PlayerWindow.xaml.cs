using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay;

/// <summary>
/// PlayerWindow / Popout Player (spec 12.2): a borderless media window hosting the
/// popped-out YouTube playback on the shared WebView2 environment. Provides native-quality
/// move/resize, a Pin toggle, polls the last-known timestamp, and reports return state to
/// the Source Window when it closes.
/// </summary>
public partial class PlayerWindow : Window
{
    // What the title needs to stay readable; buttons with another way in give up their room first.
    private const double StripTitleMinWidth = 200;

    private readonly CoreWebView2Environment _environment;
    private readonly PlacementData? _placement;
    private readonly DispatcherTimer _syncTimer;
    private readonly PlayerReturnState _returnState = new();

    // Controls fade (spec 7.1): idle/hover state machine over the chrome strip only.
    private readonly DispatcherTimer _idleTimer;
    private TimeSpan _idleDelay;                     // as chosen; the timer may be running a shorter rest of it
    private bool _stripFocusFromMouse;
    private bool _fadeEnabled;
    private bool _isDragging;
    private bool _controlsVisible = true;
    private string _accentColor = ThemeCatalog.DefaultAccentColor;

    // Strip auto-hide (spec 7.2 chrome fade): when on, an idle-hidden strip also
    // height-collapses so the video fills the window; the top-edge hover band (via the activity
    // probe — WPF sees no mouse over the WebView2 child) reveals it. Same idle source as the
    // fade, so fade-off means no auto-hide either.
    private bool _stripAutoHide;

    // Whole-window opacity (spec 7.3): two persisted levels applied as layered alpha by
    // WindowOpacityApplier. Idle ONSET shares _idleTimer with the controls fade (one idleness
    // definition); the hover-restore poll exists because WPF receives no mouse events over the
    // WebView2 child HWND, so restoring on movement over the video needs
    // a cursor probe. The poll runs while anything needs it (idle dip configured, or strip
    // auto-hide armed) — see UpdateActivityProbe. It runs at the defaults, because strip
    // auto-hide is on.
    private double _constantWindowOpacity;
    private double _idleWindowOpacity;
    private bool _windowOpacityIdle;
    private DwmCornerMode _dwmCornerMode;            // theme/override native corner shape (docs/Theme_Preset_Differences.md)
    private double _popoutCornerRadiusDip;           // large Round silhouette; resolved ThemeRadii.PopoutFrame
    private bool _customWindowRegionApplied;
    private bool _isSnapLike;
    private int _probeCursorX, _probeCursorY;        // last cursor position the activity probe saw
    private long _lastInWindowCursorMoveMs = -1;     // Clock() at the last in-window move
    private bool _pointerWasInsideWindow;
    private readonly DispatcherTimer _opacityHoverPoll;
    private readonly DispatcherTimer _pointerLeaveTimer;

    // For everything here that waits. Tests bring their own.
    internal TimeProvider Time { get; set; } = TimeProvider.System;
    private long Clock() => (long)Time.GetElapsedTime(0).TotalMilliseconds;

    private bool _navCompleted;
    private long? _waitingForPageSince;              // no answer yet: from YouTube, or before that from the browser
    private long? _unfinishedSince;                  // the page is there, and its load has not ended
    private bool _browserStarted;
    private LoadedPage _page;
    private ulong? _sentToBrowser;                   // the navigation that went on to a page outside YouTube
    private bool _closed;
    // Render-process recovery (spec 15.4): the URL a render-exit retry re-navigates to, and how
    // many automatic reloads this Popout has spent (one: see HandlePlayerProcessFailed).
    private string? _renderRecoveryUrl;
    private int _renderRecoveryAttempts;
    private int _navigationGeneration;
    private int _playerInitializationGeneration;
    private ulong? _activeNavigationId;
    private bool _syncTickInProgress;
    private bool _closing;
    private bool _capturedReturn;
    private bool _nudgedPlay;
    private bool _nudgePlayOnInitialPause;
    private bool _finalReturnPlaybackCaptured;

    private PlayerSurfaceDragBridge? _surfaceDragBridge;
    private PlayerFirstSurfaceBridge? _playerFirstSurfaceBridge;
    private Task? _surfaceDragBridgeSetup;
    private Task? _focusedBridgeSetup;
    private bool _surfaceDragQueued;
    private bool _pageSaved;

    // What was asked for and what is shown (spec 10.4). ShowView carries every change of it to the button,
    // the bar, the line and the main window's card at once.
    private readonly PopoutViewState _view;
    private int _viewTry;                            // what an older try or page still hears does not count
    private bool _focusedSurfaceActive;              // the bar has made way for the page's own buttons
    private long? _barTookOverAt;                    // and when it last came back in their place
    private PopoutPresentation _namedView;           // what the card was last told
    private int _timesGivenUpTold;
    private string? _viewPage;                       // the video of the page the view was last tried on

    // Runs only while something can still change by itself: a page that does not answer, a Focused view
    // that has to open or has to stay, a line that goes away.
    private readonly DispatcherTimer _watchTimer;
    private Notice? _pageHangs;                      // the first of these three that there is gets shown
    private Notice? _trouble;
    private Notice? _viewNotice;
    private Notice? _shownNotice;

    // Mutable navigation state: an in-place retarget (recommendation click via
    // NewWindowRequested) moves the player off its launch video, so the current URL and the target
    // the error bar's fallback reopens (Q-6) must follow the LIVE video, not the launch one.
    private string _currentUrl;
    private YouTubeTarget? _currentTarget;

    /// <summary>Raised once when the player has closed, carrying the state needed to return (spec 14).</summary>
    public event EventHandler<PlayerReturnState>? PlayerClosed;

    /// <summary>
    /// Requests the Source-owned Settings workflow. The Popout exposes the affordance but deliberately
    /// owns no global settings or persistence policy.
    /// </summary>
    internal event EventHandler? SettingsRequested;

    /// <summary>Requests saving the currently playing Popout video/playlist/bounds as a Profile.</summary>
    internal event EventHandler? SaveProfileRequested;
    /// <summary>Raised after the view that is shown or the Popout's Pin has changed, by any route.</summary>
    internal event EventHandler? ViewOrPinChanged;
    /// <summary>The view that is shown, which is not always the one that was asked for.</summary>
    internal PopoutPresentation Presentation => _view.Shown;
    internal event Action<string?>? StageTitleChanged;
    /// <summary>The page changed: YouTube moved within it, or the Popout was given another target.</summary>
    internal event EventHandler? AddressChanged;
    private YouTubeTarget? _profilePlaylist;

    // Normal watch-page minimum (spec 10.1 / 16.1); the XAML MinWidth/MinHeight seeds match.
    internal const int NormalMinWidth = 320;
    internal const int NormalMinHeight = 180;

    // Fresh-popout size when no placement is saved (the retired lastWidth/lastHeight defaults).
    internal const int DefaultWidth = 960;
    internal const int DefaultHeight = 540;

    internal TimeSpan FadeIdleDelayForTests => _idleDelay;
    internal TimeSpan PointerLeaveDelayForTests => _pointerLeaveTimer.Interval;

    public PlayerWindow(
        CoreWebView2Environment environment,
        string url,
        bool topmost,
        PlacementData? placement,
        int defaultWidth,
        int defaultHeight,
        string? accentColor = ThemeCatalog.DefaultAccentColor,
        int fadeDelayMs = PlayerAppearancePolicy.DefaultFadeDelayMs,
        YouTubeTarget? fallbackTarget = null,
        double constantWindowOpacity = WindowOpacityPolicy.Default,
        double idleWindowOpacity = WindowOpacityPolicy.Default,
        bool stripAutoHide = false,
        DwmCornerMode dwmCornerMode = DwmCornerMode.Default,
        double popoutCornerRadiusDip = 0,
        bool nudgePlayOnInitialPause = true,
        PopoutPresentation presentation = PopoutPresentation.Standard)
    {
        InitializeComponent();
        BorderlessWindowHelper.EnableExpandedResizeZones(this, HandleNativeMoveSizeStateChanged);
        BorderlessWindowHelper.EnableFullMonitorMaximize(this);

        _environment = environment;
        _currentUrl = url;
        _view = new PopoutViewState(presentation);
        _nudgePlayOnInitialPause = nudgePlayOnInitialPause;
        _currentTarget = fallbackTarget;
        _returnState.VideoId = fallbackTarget?.VideoId;   // the launch video until navigation says otherwise
        _returnState.PlaylistId = fallbackTarget?.PlaylistId;

        // Minimum (spec 10.1 / 16.1): MinWidth/MinHeight set the floor and clamp the launch size
        // up (the Math.Max below). A saved sub-minimum placement is raised to the same floor via
        // PlacementMath.EnsureMinSize (the saved bounds are physical pixels; EnsureMinSize converts
        // the DIP minimum with the saved DPI scale), so a restored window never opens unusably small.
        var minWidth = NormalMinWidth;
        var minHeight = NormalMinHeight;
        MinWidth = minWidth;
        MinHeight = minHeight;
        // ForNextLaunch on the way IN as well as on capture: a popout never LAUNCHES
        // expanded, including from pre-fix settings files that saved Maximized.
        _placement = placement is null
            ? null
            : PlacementMath.EnsureMinSize(PlacementMath.ForNextLaunch(placement)!, minWidth, minHeight);

        Width = Math.Max(MinWidth, defaultWidth);
        Height = Math.Max(MinHeight, defaultHeight);
        if (placement is null) WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Topmost = topmost;
        SeedToggleChecked(PinToggle, topmost);
        UpdatePinAffordance(topmost);

        // A Popout always starts with Fade on (v0.15.0 unlock); the toggle is session-only.
        _fadeEnabled = true;
        SeedToggleChecked(FadeToggle, true);

        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _syncTimer.Tick += SyncTimer_Tick;

        _constantWindowOpacity = WindowOpacityPolicy.Normalize(constantWindowOpacity);
        _idleWindowOpacity = WindowOpacityPolicy.Normalize(idleWindowOpacity);
        _dwmCornerMode = dwmCornerMode;
        _popoutCornerRadiusDip = NormalizeCornerRadius(popoutCornerRadiusDip);
        _opacityHoverPoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _opacityHoverPoll.Tick += OpacityHoverPoll_Tick;
        _pointerLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FadePolicy.PointerLeaveDelayMs) };
        _pointerLeaveTimer.Tick += PointerLeaveTimer_Tick;
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watchTimer.Tick += (_, _) => Watch();

        UpdatePresentationAffordance();

        // Idle timer drives the fade-out; any mouse move restarts it (spec 7.1–7.2).
        // Both timers exist before ApplyAppearance, which touches the interval AND the probe.
        _idleTimer = new DispatcherTimer();
        _idleTimer.Tick += IdleTimer_Tick;
        ApplyAppearance(accentColor, fadeDelayMs, stripAutoHide);
        // UI Automation can focus a faded button without a key press or a pointer move.
        ChromeStrip.GotKeyboardFocus += (_, _) => OnUserActivity();
        MouseMove += (_, _) => OnUserActivity();
        MouseEnter += (_, _) => OnUserActivity();
        MouseLeave += (_, _) => SchedulePointerLeaveHide();

        Loaded += (_, _) => ApplyFadeState();
        Loaded += async (_, _) => await InitializePlayerAsync();
        // OS-driven state changes (Win+Up/Down, aero snap) must keep the affordance honest too —
        // the direct calls in ToggleExpandedState cover the test lane, where unshown windows
        // never receive StateChanged.
        StateChanged += (_, _) =>
        {
            HandleWindowStateChanged();
            ApplyCornerModeToHwnd(forceRegionRefresh: true, applyDwmAttributes: false);
        };
        SizeChanged += (_, _) => ApplyCornerModeToHwnd(
            forceRegionRefresh: true, applyDwmAttributes: false);
        // Moving only matters when the Popout crosses into/out of a snap-like work-area corner.
        // Do not rebuild the HRGN (or rewrite DWM attributes) on every drag message.
        LocationChanged += (_, _) =>
        {
            // Native move/resize can emit many locations. Classify the settled snap geometry once
            // on WM_EXITSIZEMOVE; programmatic moves still classify immediately.
            if (!_isDragging) ApplyCornerModeToHwnd(applyDwmAttributes: false);
        };
        DpiChanged += (_, _) => ApplyCornerModeToHwnd(
            forceRegionRefresh: true, applyDwmAttributes: false);
        SourceInitialized += (_, _) =>
        {
            if (_placement is not null)
            {
                // Before Restore, which shows the window: FancyZones decides at the first show (spec 16.4).
                WindowPlacementService.SkipFancyZonesMoveOnOpening(this);
                WindowPlacementService.Restore(this, _placement);
            }
            // Theme-driven native corners (docs/Theme_Preset_Differences.md): explicit theme/override data, no
            // longer an opacity side effect. Default mode leaves the window DWM-pristine.
            ApplyCornerModeToHwnd();
            ApplyWindowOpacityToHwnd(animate: false);   // appear at the configured level, no flash
        };
        Closing += PlayerWindow_Closing;
        Closed += PlayerWindow_Closed;
    }

    private int BeginPlayerInitialization() => ++_playerInitializationGeneration;

    private bool IsPlayerInitializationCurrent(int generation) =>
        !_closing && generation == _playerInitializationGeneration;

    // Tests put a page without a browser in the control; the app starts the browser.
    internal Func<Task>? StartBrowserForTests { get; set; }

    internal async Task InitializePlayerAsync()
    {
        var initializationGeneration = BeginPlayerInitialization();
        _waitingForPageSince = Clock();
        UpdateWatch();
        try
        {
            await (StartBrowserForTests?.Invoke() ?? Player.EnsureCoreWebView2Async(_environment));
            if (!IsPlayerInitializationCurrent(initializationGeneration)) return;

            var core = Player.CoreWebView2;
            _browserStarted = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = true;
            core.Settings.IsStatusBarEnabled = false;

            core.NavigationStarting += Core_NavigationStarting;
            core.NewWindowRequested += Core_NewWindowRequested;
            core.ContentLoading += Core_ContentLoading;
            core.NavigationCompleted += Core_NavigationCompleted;
            core.SourceChanged += Core_SourceChanged;
            core.DocumentTitleChanged += (_, _) => UpdateStageTitleFromCore(core);
            core.ProcessFailed += (_, e) => HandlePlayerProcessFailed(e.ProcessFailedKind);

            // Register document-created scripts before Navigate. Each setup fails independently to
            // the native strip/ordinary watch page so a selector or WebView feature failure cannot
            // make the Popout unusable.
            await DragBridgeAsync(core);
            if (_view.Asked == PopoutPresentation.Focused) await FocusedBridgeAsync(core);

            // Registration awaits above may pump a close or a replacement initialization. Never
            // navigate from work that no longer owns this window's initialization generation.
            if (!IsPlayerInitializationCurrent(initializationGeneration)) return;
            GoToCurrentUrl();
            Log.Info($"Popout Player initialized (asked for {_view.Asked}).");
        }
        catch (Exception ex)
        {
            // EnsureCoreWebView2Async can finish by throwing after an intentional close. Closing is
            // already the user's answer; there is nobody left to tell.
            if (!IsPlayerInitializationCurrent(initializationGeneration)) return;
            Log.Error("Failed to initialize the Popout Player.", ex);
            _waitingForPageSince = null;
            Tell(BrowserDidNotStart());
        }
    }

    // --- Navigation policy: YouTube only (spec 15.2) ---

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
            NavigationPolicy.IsAllowed(uri))
        {
            _activeNavigationId = e.NavigationId;
            _currentUrl = e.Uri;   // for a reload: the page itself may have started this, and it may never come
            BeginNavigation();
            ResetPlaybackSamplingForNavigation();
            return;
        }

        e.Cancel = true;
        Log.Info($"Player navigation blocked, opening externally: {Log.RedactUrl(e.Uri)}");
        // If it was YouTube that answered with this address, the navigation still ends, as failed.
        if (OpenInBrowser(e.Uri, e.IsUserInitiated)) _sentToBrowser = e.NavigationId;
    }

    /// <summary>A link that nobody pressed and Windows cannot open is not worth a word.</summary>
    private bool OpenInBrowser(string url, bool pressed)
    {
        if (ExternalLinks.Open(url)) return true;
        if (pressed) Tell(new Notice("PiPlay cannot open this link.", Clock(), Passing: true));
        return false;
    }

    private void Core_ContentLoading(object? sender, CoreWebView2ContentLoadingEventArgs e)
    {
        _page = e.IsErrorPage ? LoadedPage.None : LoadedPage.There;
        if (e.NavigationId != _activeNavigationId) return;   // the page after this one is already on its way
        _waitingForPageSince = null;
        if (_page == LoadedPage.There)
        {
            _unfinishedSince = Clock();
            ForgetPageBefore();
        }
        ShowView();
    }

    private void Core_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // URL-shape proxy: WebView2 exposes no window-open disposition, so a
        // left-click on a recommendation and an explicit "open in new window" look identical. A
        // playable YouTube target stays in THIS player (ADR-0005: never a second window); anything
        // else opens in the system browser.
        e.Handled = true;
        if (!TryRetargetForNewWindow(e.Uri)) OpenInBrowser(e.Uri, e.IsUserInitiated);
    }

    /// <summary>Internal for the WPF test lane (CoreWebView2 event args cannot be constructed).</summary>
    internal bool TryRetargetForNewWindow(string uri)
    {
        if (PopoutNavigationPolicy.DecideNewWindow(
                uri, out var target, allowPlaylistPages: true) != PopoutNewWindowAction.RetargetInPlace)
            return false;
        RetargetTo(target!);
        return true;
    }

    /// <summary>Null before the browser has started. Once it is gone, the control's own getter throws.</summary>
    private CoreWebView2? LiveCore
    {
        get
        {
            try { return Player.CoreWebView2; }
            catch { return null; }
        }
    }

    internal string CurrentLiveUrl
    {
        get
        {
            try
            {
                var source = Player.CoreWebView2?.Source;
                if (!string.IsNullOrWhiteSpace(source)
                    && Uri.TryCreate(source, UriKind.Absolute, out var uri)
                    && NavigationPolicy.IsYouTubeHost(uri.Host.ToLowerInvariant()))
                {
                    return source;
                }
            }
            catch
            {
                // fallback to tracked URL
            }
            return _currentUrl;
        }
    }

    internal string? CurrentDocumentTitle
    {
        get
        {
            try { return Player.CoreWebView2?.DocumentTitle; }
            catch { return null; }
        }
    }

    internal void SetStageTitle(string? title)
    {
        if (_closing) return;
        var cleaned = CleanStageTitle(title);
        PopoutTitleText.Text = string.IsNullOrEmpty(cleaned) ? "PiPlay" : cleaned;
        ChromeDragHandle.ToolTip = string.IsNullOrEmpty(cleaned) ? "Drag to move the Popout" : cleaned;
        StageTitleChanged?.Invoke(cleaned);
    }

    private void UpdateStageTitleFromCore(CoreWebView2 core)
    {
        if (!_navCompleted || !YouTubeUrlHelper.TryParse(core.Source, out var target) || target.VideoId is null) return;
        try { SetStageTitle(core.DocumentTitle); }
        catch { /* best-effort */ }
    }

    internal static string CleanStageTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return string.Empty;
        // Same rule as the Focused overlay's script. Signed-in pages lead with the unread
        // notification count: "(3) Name - YouTube".
        var trimmed = title.Trim();
        const string suffix = " - YouTube";
        if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^suffix.Length];
        trimmed = Regex.Replace(trimmed, @"^\([0-9]{1,3}\+?\) ", "").Trim();
        return trimmed.Equals("YouTube", StringComparison.OrdinalIgnoreCase) ? string.Empty : trimmed;
    }

    internal void RetargetInPlace(
        YouTubeTarget target,
        bool topmost, PlacementData? bounds, PopoutPresentation presentation)
    {
        if (_closing) return;
        var pinChanged = Topmost != topmost;
        Topmost = topmost;
        SeedToggleChecked(PinToggle, topmost);
        UpdatePinAffordance(topmost);
        _returnState.Topmost = topmost;
        // The session Fade choice survives a retarget: nothing here may turn it
        // back on behind the toggle the user turned off for this session.
        if (bounds is not null && new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero)
        {
            var minWidth = NormalMinWidth;
            var minHeight = NormalMinHeight;
            var safeBounds = PlacementMath.EnsureMinSize(PlacementMath.ForNextLaunch(bounds)!, minWidth, minHeight);
            WindowPlacementService.Restore(this, safeBounds);
            ApplyCornerModeToHwnd(forceRegionRefresh: true, applyDwmAttributes: false);
        }
        LeavePage();   // the view is for the page that loads now, not for the one before
        _view.Ask(presentation, Clock());
        ShowView(pinChanged);
        RetargetTo(target, profileSelection: true);
    }

    /// <summary>
    /// Move this player to a new target in place, on the normal watch page. All launch-time state
    /// that the navigation invalidates follows: the return video id, the timestamp (unknown until
    /// the new page reports), and the one-shot play nudge.
    /// </summary>
    private void RetargetTo(YouTubeTarget target, bool profileSelection = false)
    {
        SetStageTitle(null);
        _profilePlaylist = target.IsPlaylistOnly && target.VideoId is null ? target : null;
        _currentTarget = target;
        if (!profileSelection)
        {
            _returnState.VideoId = target.VideoId;
            _returnState.PlaylistId = target.PlaylistId;
        }
        ResetReturnMediaStateForNewTarget();
        _nudgedPlay = false;
        _finalReturnPlaybackCaptured = false;
        _navCompleted = false;
        _syncTimer.Stop();
        _currentUrl = YouTubeUrlHelper.BuildWatchUrl(target, target.StartSeconds);

        Log.Info($"Popout retarget: {Log.RedactUrl(_currentUrl)}");
        GoToCurrentUrl();
        AddressChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>From here on a navigation that still runs says nothing. It ends as failed, and has not failed.</summary>
    private void GoToCurrentUrl()
    {
        _activeNavigationId = null;
        // A reload or retarget can stall before WebView2 even raises NavigationStarting.
        _waitingForPageSince = Clock();
        _unfinishedSince = null;
        UpdateWatch();
        Player.CoreWebView2?.Navigate(_currentUrl);
    }

    /// <summary>
    /// Track the CURRENT video for return (spec 14): YouTube SPA navigations and
    /// autoplay-advance never raise NavigationStarting, but Source follows them.
    /// </summary>
    private void Core_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        var source = Player.CoreWebView2?.Source;
        var previousVideo = _returnState.VideoId;
        if (_navCompleted) TrackReturnIdentity(source);
        FollowAddress(source);
        FollowPageForView();
        if (previousVideo != _returnState.VideoId && Player.CoreWebView2 is { } core)
        {
            // YouTube often updates its address before changing document.title on playlist Next.
            if (CleanStageTitle(core.DocumentTitle) == PopoutTitleText.Text) SetStageTitle(null);
            else UpdateStageTitleFromCore(core);
        }
    }

    private void FollowAddress(string? source)
    {
        if (!string.IsNullOrWhiteSpace(source)) _currentUrl = source;
        AddressChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Internal for the WPF test lane (CoreWebView2 event args cannot be constructed).</summary>
    internal void TrackReturnIdentity(string? source)
    {
        if (YouTubeUrlHelper.TryParse(source, out var t) && t.VideoId is not null)
        {
            if (t.VideoId != _returnState.VideoId) ResetReturnMediaStateForNewTarget();
            _returnState.VideoId = t.VideoId;
            // Follows the video, including to null: a video OUTSIDE the list (recommendation
            // click) must not return wearing the stale playlist context.
            _returnState.PlaylistId = t.PlaylistId;
        }
    }

    private async void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // A superseded navigation may complete after a newer one has started. It must not mark the
        // new document ready or restart polling against a page that is still loading.
        // CompleteNavigation sets _navCompleted for the current generation.
        if (_activeNavigationId != e.NavigationId) return;

        // It also ends as failed when YouTube answers with an error in a page of its own, or sends PiPlay
        // elsewhere while the page before is still here and still plays.
        var hasPage = e.IsSuccess || _page == LoadedPage.There;
        if (hasPage && !e.IsSuccess) FollowAddress(LiveCore?.Source);
        if (!CompleteNavigation(_navigationGeneration, hasPage)) return;
        if (!hasPage)
        {
            Log.Error($"The Popout's page did not load ({e.WebErrorStatus}).");
            Tell(_sentToBrowser == e.NavigationId ? SentToBrowser() : PageDidNotLoad());
            return;
        }

        if (OnProfilePlaylist && Player.CoreWebView2 is { } core)
        {
            await StartRetargetedPlaylistAsync(() => core.Source,
                () => YouTubeDomBridge.ReadFirstPlaylistItemUrlAsync(core));
        }
    }

    // A redirect to sign-in gets its own view. Only the list itself waits for its first row.
    private bool OnProfilePlaylist => _profilePlaylist is { } list && PopoutTargetResolver.MatchesAddress(list, _currentUrl);

    internal async Task StartRetargetedPlaylistAsync(Func<string?> source, Func<Task<string?>> readFirstItem)
    {
        if (_profilePlaylist is not { } playlist) return;
        var generation = _navigationGeneration;
        bool Current() => IsNavigationCurrent(generation) &&
            ReferenceEquals(playlist, _profilePlaylist) && PopoutTargetResolver.MatchesAddress(playlist, source());
        var item = await PopoutTargetResolver.ReadFirstPlaylistTargetAsync(playlist, readFirstItem, Current);
        if (!Current()) return;
        _profilePlaylist = null;
        if (item?.VideoId is not null) RetargetTo(item, profileSelection: true);
        else TryViewOnLoadedPage();
    }

    private int BeginNavigation()
    {
        if (_closing) return _navigationGeneration;
        _waitingForPageSince = Clock();
        _unfinishedSince = null;
        ForgetPageBefore();
        LeavePage();
        SetStageTitle(null);
        _navigationGeneration++;
        _navCompleted = false;
        _syncTimer.Stop();
        ShowView();
        return _navigationGeneration;
    }

    /// <summary>
    /// Another page is on its way, or this one is gone, and PiPlay's controls go with it. The bar stands in
    /// at once; only the new page's own, source-gated answer may hide it again.
    /// </summary>
    private void LeavePage()
    {
        _viewTry++;
        _surfaceDragBridge?.Revoke();
        _playerFirstSurfaceBridge?.Revoke();
        _view.PageLoading();
    }

    /// <summary>
    /// Lifecycle guard for navigation awaits: false once the window is closing or a newer
    /// navigation has superseded the one that captured <paramref name="generation"/>.
    /// </summary>
    private bool IsNavigationCurrent(int generation) => !_closing && generation == _navigationGeneration;

    private bool CompleteNavigation(int generation, bool succeeded)
    {
        if (!IsNavigationCurrent(generation)) return false;

        _navCompleted = succeeded;
        _waitingForPageSince = _unfinishedSince = null;
        if (!succeeded)
        {
            _syncTimer.Stop();
            _view.PageLost();
            ShowView();
            return true;
        }

        if (Player.CoreWebView2 is { } core)
        {
            TrackReturnIdentity(core.Source);
            UpdateStageTitleFromCore(core);
        }

        // The YouTube page DOM is the timestamp source. A failed navigation never starts it.
        if (!_syncTimer.IsEnabled) _syncTimer.Start();
        // A profile's playlist goes on to its first video, and the view is for that one.
        if (!OnProfilePlaylist) TryViewOnLoadedPage();
        return true;
    }

    private void ResetPlaybackSamplingForNavigation()
    {
        _navCompleted = false;
        _syncTimer.Stop();
        ResetReturnMediaStateForNewTarget();
    }

    // Where the video before stood says nothing about the next one. Sound and speed are the player's.
    private void ResetReturnMediaStateForNewTarget()
    {
        _returnState.LastKnownSeconds = null;
        _returnState.Paused = null;
    }

    // --- The view (spec 10.4) ---

    private void PlayerFirstSurfaceBridge_ActionRequested(object? sender, string action)
    {
        var heard = _viewTry;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!_closing && heard == _viewTry) HandleWindowAction(action);
        }));
    }

    private void PlayerFirstSurfaceBridge_ActiveChanged(bool active)
    {
        // Changing the WebView row while inside WebMessageReceived risks reentrancy. Until this
        // deferred positive handshake runs, the native strip remains the recovery surface.
        var heard = _viewTry;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (heard == _viewTry) ReportFocused(active);
        }));
    }

    /// <summary>The page has its Focused controls, or has lost them.</summary>
    private void ReportFocused(bool open)
    {
        if (_closing || !_view.IsWanted) return;
        _view.Report(open, Clock());
        ShowView();
    }

    /// <summary>The button asks for the view it names. It turns once that view is there.</summary>
    private void PresentationToggle_Asked(object? sender, EventArgs e) => AskForView(
        _view.Shown == PopoutPresentation.Focused ? PopoutPresentation.Standard : PopoutPresentation.Focused);

    private void AskForView(PopoutPresentation view)
    {
        if (_closing) return;
        _view.Ask(view, Clock());
        ShowView();
        OnUserActivity();
        if (_view.IsWanted) _ = TryFocusedAsync();
    }

    /// <summary>
    /// One try to open the Focused view on the loaded page; one that still loads gets its own try once it
    /// has. The drag script goes first: without the bar the window moves only by its video, so a page that
    /// does not take that script gets no buttons either. After every answer the try looks whether it is
    /// still the one that counts.
    /// </summary>
    private async Task TryFocusedAsync()
    {
        var mine = ++_viewTry;
        bool Counts() => !_closing && mine == _viewTry && _view.IsWanted && !_view.IsPageLoading;
        if (!Counts() || LiveCore is not { } core) return;

        var opens = await DragBridgeAsync(core) is { } drag && Counts() && await drag.AuthorizeAsync() && Counts() &&
            await FocusedBridgeAsync(core) is { } focused && Counts() && await focused.OpenAsync(FocusedSurfaceAppearance);
        if (opens || !Counts()) return;
        _view.Refuse();
        ShowView();
    }

    /// <summary>In Standard view too, the window moves by its video.</summary>
    private async Task LetPageDragAsync()
    {
        if (LiveCore is { } core && await DragBridgeAsync(core) is { } drag && !_closing) await drag.AuthorizeAsync();
    }

    /// <summary>The page has loaded, so from here the Focused view has its time to open.</summary>
    private void TryViewOnLoadedPage()
    {
        if (_profilePlaylist is not null && NamesVideo(_currentUrl)) _profilePlaylist = null;
        _viewPage = VideoOfWatchPage(_currentUrl);
        _view.PageLoaded(_viewPage is not null, Clock());
        ShowView();
        _ = _view.IsWanted && !_view.IsOpen ? TryFocusedAsync() : LetPageDragAsync();
    }

    /// <summary>YouTube goes from page to page without loading one. Another video is another try.</summary>
    private void FollowPageForView()
    {
        // A choice in the list can end the wait for its first row, even after a slow load.
        if (_profilePlaylist is not null && _view.IsPageLoading && _page == LoadedPage.There &&
            _waitingForPageSince is null && _unfinishedSince is null && !OnProfilePlaylist)
        {
            TryViewOnLoadedPage();
            return;
        }

        var page = VideoOfWatchPage(_currentUrl);
        if (page == _viewPage) return;
        _viewPage = page;
        _view.PageMoved(page is not null, Clock());
        ShowView();
        if (_view.IsWanted && !_view.IsOpen) _ = TryFocusedAsync();
    }

    /// <summary>The same question as the page script's own: only a watch page has a Focused view.</summary>
    private static string? VideoOfWatchPage(string? url) =>
        YouTubeUrlHelper.IsWatchUrl(url) && YouTubeUrlHelper.TryParse(url, out var target) ? target.VideoId ?? "" : null;

    /// <summary>Everything that is or names the view, after anything that can have changed it.</summary>
    private void ShowView(bool pinChanged = false)
    {
        if (_closing) return;
        if (_view.Problem == PopoutViewProblem.None) _viewNotice = null;
        else if (_view.TimesGivenUp != _timesGivenUpTold)
        {
            _timesGivenUpTold = _view.TimesGivenUp;
            Log.Info($"The Focused view is not shown ({_view.Problem}).");
            _viewNotice = _view.Problem == PopoutViewProblem.NoVideoPage
                ? new Notice("This page has no Focused view.", Clock(), Passing: true)
                : new Notice("The Focused view does not work right now.", Clock(), "Try again",
                    () => AskForView(PopoutPresentation.Focused), Passing: true);
        }

        // Whatever the page has opened, or still will: in Standard view nothing of it may stay there.
        if (!_view.BelongsInPage && _playerFirstSurfaceBridge is { MayBeInPage: true } focused)
            _ = focused.WithdrawAsync();
        ShowBarForView();
        UpdatePresentationAffordance();
        ShowNotice();
        UpdateWatch();
        if (_namedView == _view.Shown && !pinChanged) return;
        _namedView = _view.Shown;
        ViewOrPinChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The bar and the page's own buttons take turns: one of them is always there.</summary>
    private void ShowBarForView()
    {
        if (_focusedSurfaceActive == _view.IsOpen) return;
        _focusedSurfaceActive = _view.IsOpen;
        ChromeStrip.BeginAnimation(OpacityProperty, null);
        if (_focusedSurfaceActive)
        {
            HandKeyboardToVideo();
            ChromeStrip.Visibility = Visibility.Collapsed;
            ChromeStrip.IsHitTestVisible = false;
            _controlsVisible = false;
        }
        else
        {
            _barTookOverAt = Clock();
            ChromeStrip.Opacity = 1;
            ChromeStrip.Visibility = Visibility.Visible;
            ChromeStrip.IsHitTestVisible = true;
            _controlsVisible = true;
            ApplyFadeState();
        }
        UpdatePlayerResizeInset();
        UpdatePlayerCanvasBackground();
        UpdatePopoutEdgeBorder();
    }

    // --- A line about what does not work here (spec 15.4) ---

    private enum LoadedPage { None, There, Dead }

    private sealed record Notice(
        string Text, long Since, string? Button = null, Action? Press = null, bool Passing = false);

    private const int PassingNoticeMs = 10_000;
    private const int SlowPageMs = 15_000;

    private Notice BrowserDidNotStart() => new(
        "The Popout could not start its browser. Bring the video back and pop it out again.",
        Clock(), "Bring video back", Close);
    private Notice SentToBrowser() => new(
        "YouTube sent this page to your browser.", Clock(), "Bring video back", Close);
    private Notice PageDidNotLoad() => new(
        "This page did not load. Check your connection.", Clock(), "Reload", () => Reload());
    private Notice PageIsSlow() => new("YouTube is taking long to answer.", Clock(), "Reload", () => Reload());
    private Notice PageStopped() => new("The page stopped working.", Clock(), "Reload", () => Reload());
    // A page that hangs may also hold up the page that is to replace it, so no Reload here.
    private Notice PageHangs() => new("The page does not respond.", Clock(), "Bring video back", Close);

    /// <summary>What was wrong with one page is no news on the next. What passes by itself may stay that long.</summary>
    private void ForgetPageBefore()
    {
        _pageHangs = null;
        if (_trouble is { Passing: false }) _trouble = null;
    }

    /// <summary>
    /// WebView2 says that a page does not respond, and nothing when it does again. So a question waits there:
    /// the line goes with its answer, or with the page.
    /// </summary>
    private async Task TellPageHangsAsync()
    {
        if (_pageHangs is not null || LiveCore is not { } core) return;
        _pageHangs = PageHangs();
        ShowView();
        try { await core.ExecuteScriptAsync("0"); }
        catch { /* the page is gone, and that is told in its own words */ }
        _pageHangs = null;
        ShowView();
    }

    /// <summary>So long without an answer that nobody should wait for one any more.</summary>
    private bool IsPageOverdue => _waitingForPageSince is { } since && Clock() - since >= SlowPageMs;

    private void Tell(Notice trouble)
    {
        _trouble = trouble;
        ShowView();
    }

    private bool Reload()
    {
        try
        {
            GoToCurrentUrl();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The Popout's page could not be loaded again.", ex);
            return false;
        }
    }

    private bool IsNoticeShown => _shownNotice is not null;

    private void ShowNotice()
    {
        // Here, because the time of one that waits behind another goes on.
        bool IsOver(Notice? notice) => notice is { Passing: true } && Clock() - notice.Since >= PassingNoticeMs;
        if (IsOver(_trouble)) _trouble = null;
        if (IsOver(_viewNotice)) _viewNotice = null;
        var next = _pageHangs ?? _trouble ?? _viewNotice;
        if (ReferenceEquals(next, _shownNotice)) return;
        _shownNotice = next;
        // A button that goes must hand the keyboard on, or it is left on something invisible.
        if (PopoutNoticeButton.IsKeyboardFocused && next?.Button is null) Keyboard.Focus(PresentationToggle);
        PopoutNotice.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        if (next is null) return;
        if (next.Button is not null) PopoutNoticeButton.Content = next.Button;
        PopoutNoticeButton.Visibility = next.Button is null ? Visibility.Collapsed : Visibility.Visible;
        Prompt.ShowLive(PopoutNoticeText, next.Text);
        OnUserActivity();   // the bar comes up with the line
    }

    private void PopoutNoticeButton_Click(object sender, RoutedEventArgs e) => _shownNotice?.Press?.Invoke();

    private void UpdateWatch()
    {
        var wanted = !_closing && !_capturedReturn &&
            (_waitingForPageSince is not null || _unfinishedSince is not null ||
             _view.IsWanted && !_view.IsPageLoading || _shownNotice is { Passing: true });
        if (!wanted) _watchTimer.Stop();
        else if (!_watchTimer.IsEnabled) _watchTimer.Start();
    }

    internal void Watch()
    {
        if (_closing) return;
        var now = Clock();
        if (IsPageOverdue && _trouble is not { Passing: false })
        {
            _view.PageLost();
            _trouble = _browserStarted ? PageIsSlow() : BrowserDidNotStart();
        }
        // A piece of the page that never comes holds the end of its load back. The video is there all the same.
        if (_unfinishedSince is { } since && now - since >= SlowPageMs)
        {
            _unfinishedSince = null;
            if (!OnProfilePlaylist) TryViewOnLoadedPage();
        }
        _view.Settle(now);
        ShowView();
        if (_view.IsWanted && !_view.IsPageLoading) _ = CheckFocusedAsync();
    }

    /// <summary>
    /// Ask the page whether its Focused controls are there. They replace the bar, so a page that lost them
    /// without a word would leave a Popout without any.
    /// </summary>
    private async Task CheckFocusedAsync()
    {
        if (_playerFirstSurfaceBridge is { } bridge && await bridge.IsShownAsync() is { } shown && shown != _view.IsOpen)
            ReportFocused(shown);
    }

    /// <summary>Null when the browser does not take scripts; the next one who needs it tries again.</summary>
    private async Task<PlayerSurfaceDragBridge?> DragBridgeAsync(CoreWebView2 core)
    {
        if (_surfaceDragBridge is null)
        {
            if (_surfaceDragBridgeSetup is null or { IsCompleted: true })
                _surfaceDragBridgeSetup = CreateSurfaceDragBridgeAsync(core);
            await _surfaceDragBridgeSetup;
        }
        return _surfaceDragBridge;
    }

    private async Task CreateSurfaceDragBridgeAsync(CoreWebView2 core)
    {
        try
        {
            var bridge = await PlayerSurfaceDragBridge.CreateAsync(
                core, SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance);
            if (_closing)
            {
                bridge.Dispose();
                return;
            }
            bridge.DragRequested += SurfaceDragBridge_DragRequested;
            _surfaceDragBridge = bridge;
        }
        catch (Exception ex) { Log.Error("Passive player-surface dragging could not be initialized.", ex); }
    }

    private async Task<PlayerFirstSurfaceBridge?> FocusedBridgeAsync(CoreWebView2 core)
    {
        if (_playerFirstSurfaceBridge is null)
        {
            if (_focusedBridgeSetup is null or { IsCompleted: true })
                _focusedBridgeSetup = CreateFocusedBridgeAsync(core);
            await _focusedBridgeSetup;
        }
        return _playerFirstSurfaceBridge;
    }

    private async Task CreateFocusedBridgeAsync(CoreWebView2 core)
    {
        try
        {
            var bridge = await PlayerFirstSurfaceBridge.CreateAsync(core, FocusedSurfaceAppearance, Time);
            if (_closing)
            {
                bridge.Dispose();
                return;
            }
            bridge.ActionRequested += PlayerFirstSurfaceBridge_ActionRequested;
            bridge.ActiveChanged += PlayerFirstSurfaceBridge_ActiveChanged;
            _playerFirstSurfaceBridge = bridge;
        }
        catch (Exception ex) { Log.Error("Focused popout controls could not be initialized.", ex); }
    }

    private void UpdatePresentationAffordance()
    {
        var isFocused = _view.Shown == PopoutPresentation.Focused;
        SeedToggleChecked(PresentationToggle, isFocused);
        var label = isFocused ? "Switch to Standard view" : "Switch to Focused view";
        PresentationToggle.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(PresentationToggle, label);
    }

    /// <summary>Second host-side gate shared by both closed page protocols.</summary>
    private void HandleWindowAction(string? action)
    {
        switch (action)
        {
            case PlayerFirstSurfaceProtocol.ActionClose:
                // Deferred: Close() disposes the WebView2 in PlayerWindow_Closed, and this handler
                // runs inside CoreWebView2.WebMessageReceived — disposing the control inside its
                // own event callback is a documented WebView2 reentrancy hazard.
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_closing) Close();
                });
                break;
            case PlayerFirstSurfaceProtocol.ActionPinToggle:
                // The Checked/Unchecked handler owns the action now; the assignment drives it.
                PinToggle.IsChecked = PinToggle.IsChecked != true;
                break;
            case PlayerFirstSurfaceProtocol.ActionFullscreenToggle:
                ToggleExpandedState();
                break;
            case PlayerFirstSurfaceProtocol.ActionSettings:
                // The Source owns the single Settings dialog; defer for the same WebView2
                // reentrancy reason as Close.
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_closing) SettingsRequested?.Invoke(this, EventArgs.Empty);
                });
                break;
            case PlayerFirstSurfaceProtocol.ActionSaveProfile:
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_closing) SaveProfileRequested?.Invoke(this, EventArgs.Empty);
                });
                break;
            case PlayerFirstSurfaceProtocol.ActionTogglePresentation:
                Dispatcher.BeginInvoke(() =>
                {
                    AskForView(PopoutPresentation.Standard);
                });
                break;
        }
    }

    // Test seams (WPF lane).
    internal void HandleFocusedActionForTests(string action) => HandleWindowAction(action);

    // Retarget / return-state seams.
    internal string CurrentUrlForTests => _currentUrl;
    internal string? CurrentFallbackVideoIdForTests => _currentTarget?.VideoId;
    internal string? ReturnVideoId => _returnState.VideoId;
    internal string? ReturnPlaylistId => _returnState.PlaylistId;
    internal int? ReturnSecondsForTests => _returnState.LastKnownSeconds;
    internal PlacementData? LaunchPlacementForTests => _placement;

    // Strip auto-hide seams (Wpf lane): drive the collapse/reveal state machine headlessly.
    internal bool StripAutoHideForTests => _stripAutoHide;
    internal bool IsChromeStripCollapsedForTests => ChromeStrip.Visibility == Visibility.Collapsed;
    internal bool IsChromeStripHitTestVisibleForTests => ChromeStrip.IsHitTestVisible;
    internal void HideControlsForTests() => HideControls();
    internal void CompleteHideFadeForTests() => OnHideFadeCompleted();

    // Navigation/polling seams: WebView2 navigation event args cannot be constructed in the WPF
    // lane, so drive the same generation state machine directly without initializing WebView2.
    internal int BeginNavigationForTests() => BeginNavigation();
    internal bool CompleteNavigationForTests(int generation, bool succeeded) =>
        CompleteNavigation(generation, succeeded);
    internal bool IsSyncTimerRunningForTests => _syncTimer.IsEnabled;
    internal bool IsClosingForTests => _closing;
    internal int BeginPlayerInitializationForTests() => BeginPlayerInitialization();
    internal bool IsPlayerInitializationCurrentForTests(int generation) =>
        IsPlayerInitializationCurrent(generation);
    internal bool TryBeginSyncPollForTests(out int generation) => TryBeginSyncPoll(out generation);
    internal bool IsSyncPollCurrentForTests(int generation) => IsSyncPollCurrent(generation);
    internal void EndSyncPollForTests() => EndSyncPoll();

    private async void SyncTimer_Tick(object? sender, EventArgs e)
    {
        // Two independent guards, both required: the popout must not sample while it is closing or
        // once the final return state is frozen (bring-back/close), and never before the active
        // navigation completed.
        if (_closing || _finalReturnPlaybackCaptured || !_navCompleted) return;
        var core = Player.CoreWebView2;
        // Authentication/error surfaces can complete inside the normal player during redirects,
        // but they have no video state to read. Keep the cheap URL-shape check outside WebView IPC.
        if (core is null || !NamesVideo(core.Source) || !TryBeginSyncPoll(out var generation)) return;

        try
        {
            var state = await YouTubeDomBridge.ReadPlayerStateAsync(core);
            if (state is null || !IsSyncPollCurrent(generation) || _finalReturnPlaybackCaptured) return;

            if (TakePlayNudge(state))
            {
                await YouTubeDomBridge.PlayAsync(core);
                if (!IsSyncPollCurrent(generation) || _finalReturnPlaybackCaptured) return;
            }

            // Recover a title that arrived just before the SPA address change.
            if (PopoutTitleText.Text == "PiPlay") UpdateStageTitleFromCore(core);
            ApplyReturnPlaybackState(state, core.Source);
        }
        finally
        {
            EndSyncPoll();
        }
    }

    /// <summary>
    /// The popout is the active surface now: whether it came up paused and gets one nudge to play
    /// (play() is an allowed control under docs/YouTube_Compliance.md). Once any of it has played, a pause
    /// is somebody's own. A popout launched from a paused source is never nudged.
    /// </summary>
    internal bool TakePlayNudge(PlayerState state)
    {
        if (!_nudgePlayOnInitialPause || _nudgedPlay || !(state.Paused || state.HasPlayed)) return false;
        _nudgedPlay = true;
        return !state.HasPlayed;
    }

    /// <summary>A watch page, or a Short someone opened in the Popout.</summary>
    internal static bool NamesVideo(string? source) =>
        YouTubeUrlHelper.TryParse(source, out var target) && target.VideoId is not null;

    internal async Task<PlayerReturnState> CaptureReturnStateNowAsync()
    {
        _finalReturnPlaybackCaptured = true;
        _syncTimer.Stop();
        await CaptureCurrentPlaybackStateAsync();
        CaptureReturnWindowState();
        return _returnState;
    }

    // PiPlay has asked every 250 ms, so a page that takes longer than this has nothing newer to say that is
    // worth holding the video up for.
    private static readonly TimeSpan LastQuestionDeadline = TimeSpan.FromSeconds(2);

    private async Task CaptureCurrentPlaybackStateAsync()
    {
        // Without a page there is nothing to know. One that hangs says nothing, and until an overdue one
        // comes the browser holds every question back. To wait for an answer would only hold up the video.
        if (_page != LoadedPage.There || IsPageOverdue || _pageHangs is not null) return;
        try
        {
            if (Player.CoreWebView2 is not { } core) return;
            var generation = _navigationGeneration;
            var state = await YouTubeDomBridge.ReadPlayerStateAsync(core).WaitAsync(LastQuestionDeadline, Time);
            if (IsNavigationCurrent(generation) && state is not null)
                ApplyReturnPlaybackState(state, core.Source);
        }
        // A control whose browser is gone throws from its getter. The video goes back all the same.
        catch (Exception ex) { Log.Error("The Popout could not say where the video is.", ex); }
    }

    internal void ApplyReturnPlaybackState(PlayerState state, string? liveSource)
    {
        // NavigationCompleted may still be pending when Bring video back samples the mounted video.
        if (!YouTubeUrlHelper.TryParse(state.DocumentUrl, out var target) || target.VideoId is null ||
            !PopoutTargetResolver.MatchesAddress(target, liveSource)) return;
        TrackReturnIdentity(state.DocumentUrl);
        _returnState.Volume = state.Volume;
        _returnState.Muted = state.Muted;
        _returnState.PlaybackRate = state.PlaybackRate ?? _returnState.PlaybackRate;

        if (!state.IsOf(target.VideoId)) return;
        _returnState.LastKnownSeconds = state.CurrentTime ?? _returnState.LastKnownSeconds;
        _returnState.Paused = state.Paused;
    }

    private bool TryBeginSyncPoll(out int generation)
    {
        generation = _navigationGeneration;
        if (_closing || _syncTickInProgress || !_navCompleted) return false;
        _syncTickInProgress = true;
        return true;
    }

    private bool IsSyncPollCurrent(int generation) =>
        IsNavigationCurrent(generation) && _navCompleted;

    private void EndSyncPoll() => _syncTickInProgress = false;

    // --- Chrome ---

    // True while code seeds a toggle's IsChecked programmatically (ctor, retarget, affordance
    // refresh). Those assignments must not run the user-action handlers.
    private bool _seedingToggleState;

    private void SeedToggleChecked(ToggleButton toggle, bool value)
    {
        _seedingToggleState = true;
        toggle.IsChecked = value;
        _seedingToggleState = false;
    }

    // Checked/Unchecked, not Click: every activation path (mouse, keyboard, UI Automation's
    // Toggle pattern) changes IsChecked, and a mouse click fires exactly one of the two.
    private void PinToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingToggleState) return;
        ApplyTopmostFromToggle();
    }

    private void ApplyTopmostFromToggle()
    {
        var pinned = PinToggle.IsChecked == true;
        Topmost = pinned;
        UpdatePinAffordance(pinned);
        RefreshFocusedSurfaceAppearance();
        ViewOrPinChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePinAffordance(bool pinned)
    {
        var action = pinned ? "Unpin popout from top" : "Pin popout on top";
        PinToggle.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(PinToggle, action);
    }

    /// <summary>Whether the open page is a saved profile. The main window owns the profiles and says so.</summary>
    internal void ShowPageSaved(bool saved)
    {
        if (_pageSaved == saved) return;
        _pageSaved = saved;
        var label = saved ? "Saved. Edit this profile" : "Save as profile";
        SaveProfileButton.Tag = saved ? "Saved" : null;
        SaveProfileButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(SaveProfileButton, label);
        RefreshFocusedSurfaceAppearance();
    }

    private void SaveProfileButton_Click(object sender, RoutedEventArgs e) =>
        SaveProfileRequested?.Invoke(this, EventArgs.Empty);

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ChromeStrip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) FitStripButtons(e.NewSize.Width);
    }

    /// <summary>
    /// Keep the title at least <see cref="StripTitleMinWidth"/> wide: Save and Settings go first,
    /// then the Fade eye. View, Pin, Expand and Close always stay.
    /// </summary>
    private void FitStripButtons(double stripWidth)
    {
        if (stripWidth <= 0) return;
        // Beside the title: the handle's margins, the accent rail with its gap, and the resize band.
        const double titleChrome = 12 + 4 + 8 + 8;
        var room = stripWidth - titleChrome - ChromeButtons.Margin.Right - StripTitleMinWidth;
        var button = PinToggle.Width;
        ShowStripButtons(room >= 7 * button, SaveProfileButton, SettingsButton);
        ShowStripButtons(room >= 5 * button, FadeToggle);
    }

    private void ShowStripButtons(bool show, params ButtonBase[] buttons)
    {
        foreach (var button in buttons)
        {
            // A focused button must hand focus on, or the keyboard is left on something invisible.
            if (!show && button.IsKeyboardFocused) Keyboard.Focus(PresentationToggle);
            button.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ChromeStrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        // Expanded covers the monitor: there is nowhere to drag to, and DragMove on a maximized
        // borderless window misbehaves (the frame moves without un-maximizing). Restore is a
        // deliberate act (expand button / Esc), never a drag side effect.
        if (WindowState == WindowState.Maximized) return;
        try { DragMove(); }
        catch { /* DragMove throws if the button was already released */ }
        finally { OnUserActivity(); } // keep controls up briefly after a drag, then resume idle countdown
    }

    // --- Expand / restore ---

    private void ExpandButton_Click(object sender, RoutedEventArgs e) => ToggleExpandedState();

    /// <summary>
    /// The ONE expand path (Q-2): the native strip button and the Focused overlay's
    /// fullscreenToggle request land here. Maximize semantics are the decided full-monitor cover
    /// (owner decision 2026-06-10): BorderlessWindowHelper.EnableFullMonitorMaximize pins the
    /// maximized rect to the monitor, never the work area, and keeps it free of a window region.
    /// </summary>
    private void ToggleExpandedState()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        HandleWindowStateChanged();
        // Any expand path counts as activity: an
        // auto-hidden strip un-collapses, so the restore affordance is immediately reachable in
        // the new state instead of waiting for the top-edge reveal.
        OnUserActivity();
    }

    /// <summary>
    /// Runs on every StateChanged, including OS paths our toggles never see (Win+Down, aero snap),
    /// so the affordance always matches the live window state.
    /// </summary>
    private void HandleWindowStateChanged()
    {
        UpdateExpandAffordance();
        UpdatePopoutEdgeBorder();
        UpdatePlayerResizeInset();
        UpdatePlayerCanvasBackground();
        RefreshFocusedSurfaceAppearance();
    }

    /// <summary>Keep icon and tooltip truthful in both states; the UIA name stays state-neutral
    /// ("Expand or restore popout", XamlInvariantTests pins it).</summary>
    private void UpdateExpandAffordance()
    {
        var maximized = WindowState == WindowState.Maximized;
        ExpandButton.Content = FindResource(maximized ? "IconRestore" : "IconExpand");
        ExpandButton.ToolTip = maximized ? "Restore popout" : "Expand popout";
    }

    /// <summary>Esc restores an expanded popout. Only reachable while WPF
    /// owns focus — keys pressed inside the WebView2 child stay in the browser.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Only keys that use the bar turn a click into keyboard interaction.
        if (e.Key is Key.Tab or Key.Space or Key.Enter or Key.Left or Key.Right or Key.Up or Key.Down)
            _stripFocusFromMouse = false;
        Prompt.IgnoreHeld(e);
        if (!e.Handled && e.Key == Key.Escape && TryRestoreFromEscape()) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    private bool TryRestoreFromEscape()
    {
        if (WindowState != WindowState.Maximized) return false;
        WindowState = WindowState.Normal;
        HandleWindowStateChanged();
        OnUserActivity();
        return true;
    }

    // Expand/restore seams (WPF lane): KeyEventArgs needs a PresentationSource, which does not
    // exist for an unshown window — and unshown windows receive no StateChanged, so the OS path
    // is driven directly.
    internal bool HandleEscapeForTests() => TryRestoreFromEscape();
    internal void HandleWindowStateChangedForTests() => HandleWindowStateChanged();
    internal Geometry ExpandIconForTests => (Geometry)ExpandButton.Content;
    internal string ExpandToolTipForTests => (string)ExpandButton.ToolTip;

    // --- Controls fade (spec 7.1) ---

    private void FadeToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingToggleState) return;
        SetFadeEnabled(FadeToggle.IsChecked == true);
    }

    private void SetFadeEnabled(bool enabled)
    {
        _fadeEnabled = enabled;
        SeedToggleChecked(FadeToggle, enabled);
        // The tooltip states the NEXT action; the name stays state-neutral.
        FadeToggle.ToolTip = enabled ? "Stop fading the top bar" : "Fade the top bar when idle";
        ApplyFadeState();
        RefreshFocusedSurfaceAppearance();
    }

    /// <summary>
    /// Whenever the native strip is collapsed (Focused mode or auto-hidden Standard mode), the
    /// floating Popout needs its own four-sided 6 DIP WPF edge band so the WebView2 child HWND does not
    /// swallow top-edge resize (spec 16.3). Expanded stays truly full-bleed.
    /// </summary>
    private void UpdatePlayerResizeInset()
    {
        var stripHidden = _focusedSurfaceActive || ChromeStrip.Visibility == Visibility.Collapsed;
        if (stripHidden && WindowState == WindowState.Normal)
        {
            Player.Margin = new Thickness(BorderlessResizeHitTestPolicy.CollapsedResizeInsetDip);
        }
        else
        {
            Player.ClearValue(FrameworkElement.MarginProperty);
        }
    }

    private void UpdatePlayerCanvasBackground()
    {
        var borderlessVideo = _focusedSurfaceActive || ChromeStrip.Visibility == Visibility.Collapsed;
        if (borderlessVideo)
        {
            Background = Brushes.Black;
        }
        else
        {
            SetResourceReference(Control.BackgroundProperty, "AccentLetterbox");
        }
    }

    private void UpdatePopoutEdgeBorder()
    {
        var edgeAlpha = (PopoutEdgeBorder.BorderBrush as SolidColorBrush)?.Color.A
            ?? (Application.Current?.TryFindResource("PopoutAccentEdge") as SolidColorBrush)?.Color.A
            ?? 0xFF;
        var show = RoundedWindowRegionPolicy.ShouldShowPopoutEdgeBorder(
            WindowState == WindowState.Normal,
            _isSnapLike,
            _focusedSurfaceActive,
            ChromeStrip.Visibility == Visibility.Collapsed,
            _customWindowRegionApplied,
            _dwmCornerMode,
            edgeAlpha);
        PopoutEdgeBorder.BorderThickness = show ? new Thickness(1) : new Thickness(0);
    }

    internal void ApplyAppearance(string? accentColor, int fadeDelayMs, bool stripAutoHide = false)
    {
        ApplyAccentVisuals(accentColor);
        _idleDelay = TimeSpan.FromMilliseconds(fadeDelayMs);

        var autoHideTurnedOff = _stripAutoHide && !stripAutoHide;
        _stripAutoHide = stripAutoHide;
        if (autoHideTurnedOff && ChromeStrip.Visibility != Visibility.Visible) ShowControls();
        UpdateActivityProbe();

        if (_fadeEnabled && _idleTimer.IsEnabled) RestartIdleTimer();
        RefreshFocusedSurfaceAppearance();
    }

    /// <summary>Apply only the live accent surface; behavior and native-window settings stay put.</summary>
    internal void ApplyAccent(string? accentColor)
    {
        ApplyAccentVisuals(accentColor);
        RefreshFocusedSurfaceAppearance();
    }

    private void ApplyAccentVisuals(string? accentColor)
    {
        // One theme accent drives both Popout Pin and Popout Fade; the brush is
        // shared (frozen) across the toggles.
        _accentColor = ThemeCatalog.NormalizeAccentColor(accentColor);
        var accentBrush = ToggleAccent.ResolveCheckedBrush(_accentColor);
        ToggleAccent.SetCheckedBrush(PinToggle, accentBrush);
        ToggleAccent.SetCheckedBrush(FadeToggle, accentBrush);
        ToggleAccent.SetCheckedBrush(PresentationToggle, accentBrush);
        UpdatePopoutEdgeBorder();
    }

    /// <summary>What the Focused view's page controls are told, on every opening and on every change.</summary>
    internal PlayerFirstSurfaceAppearance FocusedSurfaceAppearance => new(
        _accentColor, _fadeEnabled, (int)_idleDelay.TotalMilliseconds, Topmost,
        WindowState == WindowState.Maximized, _pageSaved);

    private void RefreshFocusedSurfaceAppearance() =>
        _playerFirstSurfaceBridge?.ApplyAppearance(FocusedSurfaceAppearance);

    /// <summary>True when the effective idle opacity is a step below the active level, so the
    /// window has an idle dip to ease to. Independent of <see cref="_fadeEnabled"/>:
    /// only the strip's own hide is gated by the Fade toggle.</summary>
    private bool HasIdleOpacityDip() =>
        WindowOpacityPolicy.Effective(isIdle: true, _constantWindowOpacity, _idleWindowOpacity)
            < WindowOpacityPolicy.Effective(isIdle: false, _constantWindowOpacity, _idleWindowOpacity);

    /// <summary>Reset the fade lifecycle to match <see cref="_fadeEnabled"/>: either show-and-arm or pin visible.</summary>
    private void ApplyFadeState()
    {
        if (_fadeEnabled)
        {
            ShowControls();
            RestartIdleTimer();
        }
        else
        {
            _pointerLeaveTimer.Stop();
            ShowControls(); // disabling fade restores the "always visible" behavior immediately
            ExitWindowOpacityIdle();
            // Fade off keeps the idle timer armed for whole-window opacity only: with a
            // dip configured, the window still eases to the idle level after inactivity.
            if (HasIdleOpacityDip()) RestartIdleTimer();
            else _idleTimer.Stop();
        }
        UpdateActivityProbe();   // the fade state is a probe input (strip auto-hide gates on it)
    }

    private void OnUserActivity()
    {
        _pointerLeaveTimer.Stop();
        ExitWindowOpacityIdle();
        if (_fadeEnabled)
        {
            ShowControls();
            RestartIdleTimer();
        }
        else if (HasIdleOpacityDip())
        {
            RestartIdleTimer();   // opacity-only idleness keeps running with Fade off
        }
    }

    private void ChromeStrip_MouseLeave(object sender, MouseEventArgs e) => SchedulePointerLeaveHide();

    private void SchedulePointerLeaveHide()
    {
        if (_closing || !_fadeEnabled || _isDragging || !_controlsVisible || _focusedSurfaceActive) return;
        if (!_pointerLeaveTimer.IsEnabled)
        {
            _pointerLeaveTimer.Stop();
            _pointerLeaveTimer.Start();
        }
    }

    private void PointerLeaveTimer_Tick(object? sender, EventArgs e)
    {
        _pointerLeaveTimer.Stop();
        if (_closing || !_fadeEnabled || _isDragging || !_controlsVisible || _focusedSurfaceActive) return;
        if (ChromeStrip.IsMouseOver || IsNoticeShown) return;

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero
            && PresentationSource.FromVisual(this) is not null
            && WindowOpacityApplier.TryGetCursorPos(out var x, out var y))
        {
            var p = PointFromScreen(new Point(x, y));
            var inRect = p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight;
            if (inRect && WindowOpacityApplier.IsPointOverWindow(hwnd, x, y))
                return;
        }

        _pointerWasInsideWindow = false;
        _idleTimer.Stop();
        HideControls();
        EnterWindowOpacityIdle();
        if (_controlsVisible) RestartIdleTimer();   // the keyboard is on the bar; it will leave
    }

    private void RestartIdleTimer() => RestartIdleTimer(_idleDelay);

    private void RestartIdleTimer(TimeSpan rest)
    {
        _idleTimer.Stop();
        _idleTimer.Interval = rest;
        _idleTimer.Start();
    }

    private void IdleTimer_Tick(object? sender, EventArgs e)
    {
        _idleTimer.Stop();
        // Activity WPF couldn't see: the probe watches the WebView2 area (no WPF mouse events
        // there). The delay counts from the last movement, so only the rest of it is left to wait:
        // a whole new delay would make it up to twice as long.
        // This feeds the ONE idleness definition, holding up both the strip and the window
        // opacity. The probe runs while an idle dip is configured or strip auto-hide is armed.
        if (_opacityHoverPoll.IsEnabled && _lastInWindowCursorMoveMs >= 0)
        {
            var rest = _idleDelay - TimeSpan.FromMilliseconds(Clock() - _lastInWindowCursorMoveMs);
            if (rest > TimeSpan.Zero)
            {
                RestartIdleTimer(rest);
                return;
            }
        }
        if (IsNoticeShown)
        {
            RestartIdleTimer();   // the line stays readable, and the bar has the way out
            return;
        }
        if (FadePolicy.ShouldHide(_fadeEnabled, ChromeStrip.IsMouseOver, _isDragging, idleElapsed: true))
        {
            HideControls();
            // Window opacity idles on the SAME tick with the SAME inputs (one idleness definition,
            // spec 7.1–7.3).
            EnterWindowOpacityIdle();
            if (_controlsVisible) RestartIdleTimer();   // the keyboard is on the bar; it will leave
        }
        else if (!_fadeEnabled && HasIdleOpacityDip())
        {
            // Fade off: the strip stays visible, but a configured idle dip still eases in.
            EnterWindowOpacityIdle();
        }
        else if (_fadeEnabled)
        {
            // Something is still holding controls up (pointer over the strip / mid-drag); re-arm.
            RestartIdleTimer();
        }
    }

    // --- Whole-window opacity (spec 7.3) ---

    internal (double Constant, double Idle) WindowOpacityLevelsForTests => (_constantWindowOpacity, _idleWindowOpacity);
    internal bool IsWindowOpacityIdleForTests => _windowOpacityIdle;
    internal bool IsOpacityHoverPollRunningForTests => _opacityHoverPoll.IsEnabled;
    internal bool IsPointerLeaveTimerRunningForTests => _pointerLeaveTimer.IsEnabled;
    internal TimeSpan IdleRestForTests => _idleTimer.Interval;
    internal void PointerMovedOverWindowForTests(double y) => PointerMovedOverWindow(y);
    internal void SchedulePointerLeaveHideForTests() => SchedulePointerLeaveHide();
    internal void TriggerPointerLeaveTickForTests() => PointerLeaveTimer_Tick(null, EventArgs.Empty);
    internal void EnterWindowOpacityIdleForTests() => EnterWindowOpacityIdle();
    internal void OnUserActivityForTests() => OnUserActivity();
    internal void TriggerIdleTickForTests() => IdleTimer_Tick(null, EventArgs.Empty);
    internal bool FadeEnabledForTests => _fadeEnabled;
    internal bool IsClosedForTests => _closed;
    internal string? RenderRecoveryUrlForTests => _renderRecoveryUrl;
    internal int RenderRecoveryAttemptsForTests => _renderRecoveryAttempts;
    internal void HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind kind) =>
        HandlePlayerProcessFailed(kind);

    /// <summary>
    /// The Popout's own WebView2 process failure (spec 15.4). Non-page-gone kinds are recovered by
    /// WebView2 and only logged (BrowserFailurePolicy). A render-process exit leaves the core
    /// alive: re-navigate the current URL to clear the dead document, once per Popout. A
    /// browser-process exit killed the shared environment, so the window cannot recover in place
    /// and closes through the normal path (the return state and Source-side restore run there,
    /// guarded).
    /// </summary>
    private void HandlePlayerProcessFailed(CoreWebView2ProcessFailedKind kind)
    {
        if (_closing) return;
        Log.Error($"Popout WebView2 process failed ({kind}).");
        if (kind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) _ = TellPageHangsAsync();
        if (!BrowserFailurePolicy.IsPageGone(kind)) return;

        if (!BrowserFailurePolicy.RequiresBrowserRebuild(kind))
        {
            _page = LoadedPage.Dead;
            _navCompleted = false;
            _activeNavigationId = null;   // one that still ran has ended with the page
            _waitingForPageSince = _unfinishedSince = null;
            _pageHangs = null;
            _syncTimer.Stop();
            LeavePage();
            // One automatic reload only: a renderer that crashes again on reload must not loop
            // crash -> reload -> crash for as long as the Popout stays open. After that, WebView2's
            // own crash page stays and the user decides.
            if (_renderRecoveryAttempts > 0)
            {
                Log.Error("Popout render process failed again after its automatic reload; leaving the crash page.");
                _view.PageLost();
                Tell(PageStopped());
                return;
            }
            _renderRecoveryAttempts++;
            _renderRecoveryUrl = _currentUrl;
            Tell(Reload()
                ? new Notice("The page stopped working. PiPlay loaded it again.", Clock(), Passing: true)
                : PageStopped());
            return;
        }
        Dispatcher.BeginInvoke(() => { if (!_closing) Close(); });
    }

    /// <summary>Live re-apply seam, called by MainWindow for settings changes and the dialog's
    /// live preview (mirrors <see cref="ApplyAppearance"/>). The preview passes
    /// <paramref name="animate"/> = false: a slider drag fires per tick, and restarting the fade
    /// animation on every tick would stair-step — the drag itself is the animation.</summary>
    internal void ApplyWindowOpacity(double constantOpacity, double idleOpacity, bool animate = true)
    {
        var constant = WindowOpacityPolicy.Normalize(constantOpacity);
        var idle = WindowOpacityPolicy.Normalize(idleOpacity);
        var activePreview = !animate && constant != _constantWindowOpacity;   // the "In use" slider drag
        _constantWindowOpacity = constant;
        _idleWindowOpacity = idle;
        if (activePreview && _windowOpacityIdle)
        {
            // Previewing a new ACTIVE level must be visible on an idle Popout too:
            // leaving idle is enough; normal activity logic re-arms idleness afterwards.
            ExitWindowOpacityIdle();
            if (_fadeEnabled || HasIdleOpacityDip()) RestartIdleTimer();
        }
        ApplyWindowOpacityToHwnd(animate);
    }

    private void ApplyWindowOpacityToHwnd(bool animate)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;   // SourceInitialized applies the initial state

        var active = WindowOpacityPolicy.Effective(isIdle: false, _constantWindowOpacity, _idleWindowOpacity);
        var idle = WindowOpacityPolicy.Effective(isIdle: true, _constantWindowOpacity, _idleWindowOpacity);
        // Corner shape is theme/override data applied separately (ApplyCornerMode) — opacity no
        // longer drives DWM rounding (docs/Theme_Preset_Differences.md).
        WindowOpacityApplier.Apply(hwnd, _windowOpacityIdle ? idle : active, animate);
        UpdateActivityProbe();
    }

    private void SurfaceDragBridge_DragRequested(object? sender, EventArgs e)
    {
        if (_surfaceDragQueued || _closing) return;
        _surfaceDragQueued = true;
        // The final native handoff is PostMessage, so this stays non-blocking while avoiding a
        // second dispatcher hop that could miss a short drag after the physical button is released.
        ExecuteSurfaceDragRequest(
            BorderlessWindowHelper.IsLeftButtonDown,
            () => BorderlessWindowHelper.TryBeginWindowMove(this));
    }

    private void ExecuteSurfaceDragRequest(Func<bool> leftButtonDown, Func<bool> beginWindowMove)
    {
        try
        {
            if (!PlayerSurfaceDragPolicy.CanBegin(
                    _closing, WindowState == WindowState.Normal, leftButtonDown())) return;
            // TryBeginWindowMove posts SC_MOVE and returns before Windows enters its modal loop.
            // WM_ENTERSIZEMOVE/WM_EXITSIZEMOVE drive _isDragging and idle timing truthfully.
            beginWindowMove();
        }
        finally
        {
            _surfaceDragQueued = false;
        }
    }

    private void HandleNativeMoveSizeStateChanged(bool active)
    {
        if (_closing)
        {
            _isDragging = false;
            return;
        }
        if (_isDragging == active) return;
        _isDragging = active;
        if (active)
        {
            _idleTimer.Stop();
            // Moving the window is activity, but do not reveal an intentionally hidden strip.
            ExitWindowOpacityIdle();
            return;
        }

        ExitWindowOpacityIdle();
        // Movement has settled: classify snap/work-area geometry once and clear/apply the custom
        // region as needed. SizeChanged kept an existing floating region fitted during resize.
        ApplyCornerModeToHwnd(applyDwmAttributes: false);
        if (_fadeEnabled || HasIdleOpacityDip()) RestartIdleTimer();
    }

    // Headless WPF seam: exercise the guarded queued handoff without entering a native modal loop.
    internal void ExecuteSurfaceDragRequestForTests(bool leftButtonDown, Action beginWindowMove)
    {
        _surfaceDragQueued = true;
        ExecuteSurfaceDragRequest(() => leftButtonDown, () =>
        {
            beginWindowMove();
            return true;
        });
    }

    internal bool IsSurfaceDragQueuedForTests => _surfaceDragQueued;
    internal bool IsDraggingForTests => _isDragging;
    internal bool IsIdleTimerRunningForTests => _idleTimer.IsEnabled;
    internal void HandleNativeMoveSizeStateChangedForTests(bool active) =>
        HandleNativeMoveSizeStateChanged(active);
    internal PopoutPresentation AskedViewForTests => _view.Asked;
    internal bool IsFocusedSurfaceActiveForTests => _focusedSurfaceActive;
    internal bool IsWatchingForTests => _watchTimer.IsEnabled;
    internal void ApplyFocusedSurfaceActiveForTests(bool active) => ReportFocused(active);

    /// <summary>Live re-apply seam for both the DWM fallback and the large Popout frame radius.</summary>
    internal void ApplyCornerAppearance(DwmCornerMode mode, double popoutCornerRadiusDip)
    {
        _dwmCornerMode = mode;
        _popoutCornerRadiusDip = NormalizeCornerRadius(popoutCornerRadiusDip);
        ApplyCornerModeToHwnd(forceRegionRefresh: true);
    }

    private void ApplyCornerModeToHwnd(bool forceRegionRefresh = false, bool applyDwmAttributes = true)
    {
        if (_closing) return;
        UpdatePopoutEdgeBorder();
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;   // SourceInitialized applies the initial state
        if (applyDwmAttributes)
        {
            WindowOpacityApplier.SetCornerMode(hwnd, _dwmCornerMode);
            WindowOpacityApplier.SetBorderColor(hwnd, suppress: true); // Borderless: no Win11 frame hairline
        }

        _isSnapLike = WindowState == WindowState.Normal && (_isDragging
            ? _isSnapLike
            : RoundedWindowRegionApplier.IsSnapLike(hwnd));
        var canApplyRegion = RoundedWindowRegionPolicy.CanApply(
            _dwmCornerMode,
            _popoutCornerRadiusDip,
            WindowState == WindowState.Normal);
        // Snap classification crosses several native APIs. Ineligible modes skip it entirely;
        // during a live move/resize, preserve the prior decision and classify once on native exit.
        var shouldApplyRegion = canApplyRegion && (_isDragging
            ? _customWindowRegionApplied
            : !_isSnapLike);

        if (shouldApplyRegion)
        {
            if (forceRegionRefresh || !_customWindowRegionApplied)
            {
                var regionWasApplied = _customWindowRegionApplied;
                _customWindowRegionApplied = RoundedWindowRegionApplier.Apply(hwnd, _popoutCornerRadiusDip);
                // A stale region is worse than falling back to DWM: after a failed resize/DPI refresh
                // it could crop the live window to the previous bounds. If both replacement and
                // cleanup fail, retain ownership bookkeeping so the next lifecycle event retries.
                if (!_customWindowRegionApplied && regionWasApplied)
                    _customWindowRegionApplied = !RoundedWindowRegionApplier.Clear(hwnd);
            }
        }
        else if (_customWindowRegionApplied)
        {
            if (RoundedWindowRegionApplier.Clear(hwnd)) _customWindowRegionApplied = false;
        }

        UpdatePopoutEdgeBorder();
    }

    private static double NormalizeCornerRadius(double radiusDip) =>
        double.IsFinite(radiusDip) && radiusDip > 0 ? radiusDip : 0;

    /// <summary>
    /// The activity probe covers the WebView2 area WPF can't see. It runs for as long as
    /// something needs it: an idle opacity dip (prevent onset during movement, restore after) or
    /// the auto-hiding strip (top-edge reveal). Off at defaults, so default-look behavior never
    /// pays for it.
    /// </summary>
    private void UpdateActivityProbe()
    {
        var active = WindowOpacityPolicy.Effective(isIdle: false, _constantWindowOpacity, _idleWindowOpacity);
        var idle = WindowOpacityPolicy.Effective(isIdle: true, _constantWindowOpacity, _idleWindowOpacity);
        var wanted = (idle < active || (_stripAutoHide && _fadeEnabled)) &&
                     new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero;
        if (wanted && !_opacityHoverPoll.IsEnabled) _opacityHoverPoll.Start();
        else if (!wanted) _opacityHoverPoll.Stop();
    }

    private void EnterWindowOpacityIdle()
    {
        if (_windowOpacityIdle) return;
        _windowOpacityIdle = true;
        ApplyWindowOpacityToHwnd(animate: true);
    }

    private void ExitWindowOpacityIdle()
    {
        if (!_windowOpacityIdle) return;
        _windowOpacityIdle = false;
        ApplyWindowOpacityToHwnd(animate: true);
    }

    /// <summary>
    /// Activity sensor for the area WPF can't see (the WebView2 child swallows all mouse input):
    /// records the last cursor MOVE over this window so idle onset is prevented during sustained
    /// movement over the video, and restores immediately when movement happens while opacity-idle
    /// — spec 7.3 "hover restores full opacity". A cursor parked on the video still goes (and
    /// stays) idle.
    /// </summary>
    private void OpacityHoverPoll_Tick(object? sender, EventArgs e)
    {
        if (!WindowOpacityApplier.TryGetCursorPos(out var x, out var y)) return;
        var moved = x != _probeCursorX || y != _probeCursorY;
        _probeCursorX = x;
        _probeCursorY = y;
        if (PresentationSource.FromVisual(this) is null) return;

        var p = PointFromScreen(new Point(x, y));
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var insideRect = p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight;
        var isOverWindow = insideRect && hwnd != IntPtr.Zero && WindowOpacityApplier.IsPointOverWindow(hwnd, x, y);
        if (!isOverWindow)
        {
            if (_pointerWasInsideWindow) SchedulePointerLeaveHide();
            return;
        }

        _pointerWasInsideWindow = true;
        _pointerLeaveTimer.Stop();
        if (moved) PointerMovedOverWindow(p.Y);
    }

    private void PointerMovedOverWindow(double y)
    {
        _lastInWindowCursorMoveMs = Clock();

        // Top-edge band reveals a collapsed strip (spec 7.2: hover restores full chrome), keeping
        // the outermost 6 DIP resize rim free of reveal-induced jumps (POP-02).
        if (!_focusedSurfaceActive && _stripAutoHide &&
            y >= BorderlessResizeHitTestPolicy.CollapsedResizeInsetDip &&
            y <= FadePolicy.TopEdgeRevealBandDip &&
            !BorderlessWindowHelper.IsLeftButtonDown() &&
            ChromeStrip.Visibility != Visibility.Visible)
        {
            OnUserActivity();
            return;
        }

        // Movement elsewhere over the video restores window opacity (spec 7.3) and re-arms
        // idleness WITHOUT popping the strip up — the strip reveals only via its own hover paths.
        if (_windowOpacityIdle)
        {
            ExitWindowOpacityIdle();
            RestartIdleTimer();
        }
    }

    private void ShowControls()
    {
        if (_focusedSurfaceActive)
        {
            _controlsVisible = false;
            ChromeStrip.IsHitTestVisible = false;
            ChromeStrip.Visibility = Visibility.Collapsed;
            UpdatePopoutEdgeBorder();
            UpdatePlayerResizeInset();
            UpdatePlayerCanvasBackground();
            return;
        }
        // Un-collapse first (strip auto-hide): the reveal must restore the layout row before the
        // opacity fade-in has anything to fade in.
        if (ChromeStrip.Visibility != Visibility.Visible) ChromeStrip.Visibility = Visibility.Visible;
        UpdatePopoutEdgeBorder();
        UpdatePlayerResizeInset();
        UpdatePlayerCanvasBackground();
        if (_controlsVisible && ChromeStrip.IsHitTestVisible) return;
        _controlsVisible = true;
        ChromeStrip.IsHitTestVisible = true;
        AnimateStripOpacity(1.0);
    }

    private void HideControls()
    {
        if (_focusedSurfaceActive || IsNoticeShown) return;
        // Keyboard focus inside the strip wins over auto-hide: collapsing the
        // row mid-keystroke yanks both the visual and the hit-testing out from under the user.
        if (KeyboardFocusWithinChromeStrip()) return;
        if (!_controlsVisible) return;
        _controlsVisible = false;
        // Drop hit-testing only once fully faded so a hidden strip can't swallow clicks (Q-8).
        AnimateStripOpacity(0.0, onCompleted: OnHideFadeCompleted);
    }

    /// <summary>Runs when the hide fade finishes (and from the test seam: animation clocks only
    /// tick once a window has rendered, so the Wpf lane drives this directly).</summary>
    private void OnHideFadeCompleted()
    {
        if (_controlsVisible) return;   // re-shown mid-fade: leave it interactive
        if (KeyboardFocusWithinChromeStrip()) return;   // focus moved in mid-fade: keep it interactive
        HandKeyboardToVideo();
        ChromeStrip.IsHitTestVisible = false;
        // Strip auto-hide: once fully faded, also height-collapse so the video fills
        // the window; the top-edge hover band or any reveal path restores the row.
        if (_stripAutoHide) ChromeStrip.Visibility = Visibility.Collapsed;
        UpdatePopoutEdgeBorder();
        UpdatePlayerResizeInset();
        UpdatePlayerCanvasBackground();
    }

    /// <summary>
    /// True while someone uses the strip with the keyboard: it must not collapse or stop taking input out
    /// from under that focus. A click leaves the focus on its button too, and that says nothing.
    /// </summary>
    private bool KeyboardFocusWithinChromeStrip() =>
        !_stripFocusFromMouse &&
        Keyboard.FocusedElement is DependencyObject focused && ChromeStrip.IsAncestorOf(focused);

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        _stripFocusFromMouse = true;
        // The bar has come up where the page's own buttons were. The second click of a double click on one of
        // them is not meant for the bar. The page's script does the same the other way round.
        if (_barTookOverAt is { } since && Clock() - since < JustCameUpMs &&
            e.OriginalSource is Visual pressed && ChromeStrip.IsAncestorOf(pressed)) e.Handled = true;
        base.OnPreviewMouseDown(e);
    }

    /// <summary>The usual time of a double click, and a little for the switch between its two clicks.</summary>
    private const int JustCameUpMs = 600;

    /// <summary>
    /// The bar goes, so the keyboard goes on to the video, as after a click on it. On a button that nobody
    /// sees, Space would still press it. Escape still comes back here from the page.
    /// </summary>
    private void HandKeyboardToVideo()
    {
        // A screen reader can return to the bar later without sending a key.
        _stripFocusFromMouse = false;
        if (ChromeStrip.IsKeyboardFocusWithin && !Player.Focus()) Keyboard.ClearFocus();
    }

    private void AnimateStripOpacity(double to, Action? onCompleted = null)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(FadePolicy.FadeDurationMs));
        if (onCompleted is not null) animation.Completed += (_, _) => onCompleted();
        ChromeStrip.BeginAnimation(OpacityProperty, animation);
    }

    // --- Close / return (spec 14) ---

    private void PlayerWindow_Closing(object? sender, CancelEventArgs e)
    {
        // Set this before stopping timers/disposing state so every outstanding await can recognize
        // an intentional shutdown and decline to publish stale state or show failure UI.
        _closing = true;
        _playerInitializationGeneration++;
        _finalReturnPlaybackCaptured = true;
        CaptureReturnWindowState();
    }

    /// <summary>
    /// Also driven by <see cref="CaptureReturnStateNowAsync"/> when the source window brings
    /// playback back without closing the popout first.
    /// </summary>
    private void CaptureReturnWindowState()
    {
        if (_capturedReturn) return;
        _capturedReturn = true;

        _syncTimer.Stop();
        _idleTimer.Stop();
        _pointerLeaveTimer.Stop();
        _opacityHoverPoll.Stop();
        _watchTimer.Stop();
        _returnState.Topmost = Topmost;
        // ForNextLaunch: closing expanded must not make the NEXT popout launch
        // expanded — the capture keeps the prior normal bounds and drops only the maximized flag.
        _returnState.Placement = PlacementMath.ForNextLaunch(WindowPlacementService.TryCapture(this));
    }

    private void PlayerWindow_Closed(object? sender, EventArgs e)
    {
        _closed = true;
        try { _surfaceDragBridge?.Dispose(); } catch { /* ignore */ }
        try { _playerFirstSurfaceBridge?.Dispose(); } catch { /* ignore */ }
        try { Player.Dispose(); } catch { /* ignore */ }

        PlayerClosed?.Invoke(this, _returnState);
        Log.Info($"Popout Player closed; lastKnownSeconds=" +
                 $"{(_returnState.LastKnownSeconds?.ToString() ?? "unknown")}.");
    }
}
