using System.ComponentModel;
using System.Diagnostics;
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
    // Segoe MDL2 caption glyphs (kept as escapes so the source stays plain ASCII).
    private const string GlyphMaximize = "";
    private const string GlyphRestore = "";

    private readonly CoreWebView2Environment _environment;
    private readonly PlacementData? _placement;
    private readonly DispatcherTimer _syncTimer;
    private readonly PlayerReturnState _returnState = new();

    // Expand/restore (overhaul Task 4): true only while a compact fullscreen ELEMENT (the shell's
    // YouTube fullscreen button) caused the expansion, so exiting element fullscreen restores the
    // window without un-expanding one the user expanded deliberately.
    private bool _maximizedForFullScreenElement;

    // Mutable: the compact fallback (spec 10.3 / Q-6) flips the window to normal-mode behavior in
    // place, so the mode-dependent seams (timestamp source, minimum size) follow the live surface.
    private PlaybackMode _mode;

    // Controls fade (spec 7.1): idle/hover state machine over the chrome strip only.
    private readonly DispatcherTimer _idleTimer;
    private bool _fadeEnabled;
    private bool _isDragging;
    private bool _controlsVisible = true;
    private string _accentColor = ThemeCatalog.DefaultAccentColor;

    // Strip auto-hide (spec 7.2 chrome fade, Phase 4): when on, an idle-hidden strip also
    // height-collapses so the video fills the window; the top-edge hover band (via the activity
    // probe — WPF sees no mouse over the WebView2 child) reveals it. Same idle source as the
    // fade, so fade-off means no auto-hide either.
    private bool _stripAutoHide;

    // Whole-window opacity (spec 7.3, Phase 4): two persisted levels applied as layered alpha by
    // WindowOpacityApplier. Idle ONSET shares _idleTimer with the controls fade (one idleness
    // definition); the hover-restore poll exists because WPF receives no mouse events over the
    // WebView2 child HWND (Stage 0 spike finding), so restoring on movement over the video needs
    // a cursor probe. The poll runs while anything needs it (idle dip configured, or strip
    // auto-hide armed) — see UpdateActivityProbe; off at defaults.
    private double _constantWindowOpacity;
    private double _idleWindowOpacity;
    private bool _windowOpacityIdle;
    private DwmCornerMode _dwmCornerMode;            // theme/override native corner shape (docs/Theme_Preset_Differences.md)
    private double _popoutCornerRadiusDip;           // large Round silhouette; resolved ThemeRadii.PopoutFrame
    private bool _customWindowRegionApplied;
    private bool _isSnapLike;
    private int _probeCursorX, _probeCursorY;        // last cursor position the activity probe saw
    private long _lastInWindowCursorMoveMs = -1;     // Environment.TickCount64 of the last in-window move
    private bool _pointerWasInsideWindow;
    private readonly DispatcherTimer _opacityHoverPoll;
    private readonly DispatcherTimer _pointerLeaveTimer;

    private bool _navCompleted;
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

    // Compact (shell) mode only: the host side of the IFrame-API bridge (spec 10.3), the one-shot
    // "the IFrame API never came up" watchdog, and the one-way fallback latch.
    private PlayerShellBridge? _shellBridge;
    private PlayerSurfaceDragBridge? _surfaceDragBridge;
    private PlayerFirstSurfaceBridge? _playerFirstSurfaceBridge;
    private bool _surfaceDragQueued;
    private bool _surfaceDragAvailable;
    private bool _focusedOverlayReady;
    private bool _focusedSurfaceActive;
    private readonly DispatcherTimer _shellReadyTimer;
    private bool _fellBack;

    private PopoutPresentation _presentation;

    // Mutable navigation state (overhaul Task 3): an in-place retarget (recommendation click via
    // NewWindowRequested) moves the player off its launch video, so the current URL and the target
    // the error bar's fallback reopens (Stage 4 / Q-6) must follow the LIVE video, not the launch one.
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
    internal event Action<string?>? StageTitleChanged;
    private YouTubeTarget? _profilePlaylist;
    private Task? _focusedBridgeSetup;

    internal TimeSpan FadeIdleDelayForTests => _idleTimer.Interval;
    internal TimeSpan PointerLeaveDelayForTests => _pointerLeaveTimer.Interval;

    public PlayerWindow(
        CoreWebView2Environment environment,
        string url,
        bool topmost,
        PlacementData? placement,
        int defaultWidth,
        int defaultHeight,
        bool fadeEnabled,
        string? accentColor = ThemeCatalog.DefaultAccentColor,
        int fadeIdleDelayMs = PlayerAppearancePolicy.DefaultFadeIdleDelayMs,
        PlaybackMode mode = PlaybackMode.Normal,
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
        _mode = mode;
        _presentation = presentation;
        _nudgePlayOnInitialPause = nudgePlayOnInitialPause;
        _currentTarget = fallbackTarget;
        _returnState.VideoId = fallbackTarget?.VideoId;   // the launch video until navigation says otherwise
        _returnState.PlaylistId = fallbackTarget?.PlaylistId;

        // Mode-specific minimum (spec 10.2 / 16.1): compact embed mode needs a larger floor than the
        // 320x180 normal minimum so the embedded player controls stay usable. MinWidth/MinHeight set
        // the floor and clamp the launch size up (the Math.Max below). A saved sub-minimum placement
        // is raised to the same floor via PlacementMath.EnsureMinSize (the saved bounds are physical
        // pixels; EnsureMinSize converts the DIP minimum with the saved DPI scale), so a window
        // restored across modes never opens below the mode minimum.
        var minWidth = PlaybackModePolicy.MinWidthFor(mode);
        var minHeight = PlaybackModePolicy.MinHeightFor(mode);
        MinWidth = minWidth;
        MinHeight = minHeight;
        // ForNextLaunch on the way IN as well as on capture (Task 4): a popout never LAUNCHES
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

        _fadeEnabled = fadeEnabled;
        SeedToggleChecked(FadeToggle, fadeEnabled);
        _returnState.FadeEnabled = fadeEnabled;

        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _syncTimer.Tick += SyncTimer_Tick;

        // Compact only: if the shell never sends ANY bridge message (ready/state/error) within the
        // policy window, the IFrame API is dead (blocked script, offline) — surface the error bar
        // (spec 10.3 / Q-6). Any inbound message stops it.
        _shellReadyTimer = new DispatcherTimer { Interval = PlayerShellErrorPolicy.ReadyTimeout };
        _shellReadyTimer.Tick += ShellReadyTimer_Tick;

        _constantWindowOpacity = WindowOpacityPolicy.Normalize(constantWindowOpacity);
        _idleWindowOpacity = WindowOpacityPolicy.Normalize(idleWindowOpacity);
        _dwmCornerMode = dwmCornerMode;
        _popoutCornerRadiusDip = NormalizeCornerRadius(popoutCornerRadiusDip);
        _opacityHoverPoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _opacityHoverPoll.Tick += OpacityHoverPoll_Tick;
        _pointerLeaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FadePolicy.PointerLeaveDelayMs) };
        _pointerLeaveTimer.Tick += PointerLeaveTimer_Tick;

        UpdatePresentationAffordance();

        // Idle timer drives the fade-out; any mouse move restarts it (spec 7.1–7.2).
        // Both timers exist before ApplyAppearance, which touches the interval AND the probe.
        _idleTimer = new DispatcherTimer();
        _idleTimer.Tick += IdleTimer_Tick;
        ApplyAppearance(accentColor, fadeIdleDelayMs, stripAutoHide);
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
            if (_placement is not null) WindowPlacementService.Restore(this, _placement);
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

    private async Task InitializePlayerAsync()
    {
        var initializationGeneration = BeginPlayerInitialization();
        try
        {
            await Player.EnsureCoreWebView2Async(_environment);
            if (!IsPlayerInitializationCurrent(initializationGeneration)) return;

            var core = Player.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = true;
            core.Settings.IsStatusBarEnabled = false;

            core.NavigationStarting += Core_NavigationStarting;
            core.NewWindowRequested += Core_NewWindowRequested;
            core.NavigationCompleted += Core_NavigationCompleted;
            core.SourceChanged += Core_SourceChanged;
            core.DocumentTitleChanged += (_, _) => UpdateStageTitleFromCore(core);
            core.ProcessFailed += (_, e) => HandlePlayerProcessFailed(e.ProcessFailedKind);
            // Secondary expand route (overhaul Task 4): the compact shell's YouTube fullscreen
            // button raises a fullscreen ELEMENT that today fills only the WebView bounds the
            // player already fills — honor it as window expansion. The handler gates on the LIVE
            // mode, so the normal watch page gains no new fullscreen invariant.
            core.ContainsFullScreenElementChanged += (_, _) =>
                ApplyFullScreenElementState(core.ContainsFullScreenElement);

            if (_mode == PlaybackMode.Compact)
            {
                // Compact mode hosts the local shell (spec 10.3): map its virtual host before
                // navigating, then let the shell bridge (IFrame API state) drive the return timestamp.
                WebViewEnvironmentService.MapShellVirtualHost(core);
                _shellBridge = new PlayerShellBridge(core);
                _shellBridge.Ready += ShellBridge_Ready;
                _shellBridge.StateReceived += ShellBridge_StateReceived;
                _shellBridge.ErrorReceived += ShellBridge_ErrorReceived;
                _shellBridge.RequestReceived += ShellBridge_RequestReceived;
            }

            // Register document-created scripts before Navigate. Each setup fails independently to
            // the native strip/ordinary watch page so a selector or WebView feature failure cannot
            // make the Popout unusable.
            try
            {
                var surfaceDragBridge = await PlayerSurfaceDragBridge.CreateAsync(
                    core, SystemParameters.MinimumHorizontalDragDistance,
                    SystemParameters.MinimumVerticalDragDistance);
                if (!IsPlayerInitializationCurrent(initializationGeneration))
                {
                    surfaceDragBridge.Dispose();
                    return;
                }

                surfaceDragBridge.DragRequested += SurfaceDragBridge_DragRequested;
                surfaceDragBridge.AvailabilityChanged += SurfaceDragBridge_AvailabilityChanged;
                _surfaceDragBridge = surfaceDragBridge;
            }
            catch (Exception ex)
            {
                if (!IsPlayerInitializationCurrent(initializationGeneration)) return;
                Log.Error("Passive player-surface dragging could not be initialized.", ex);
            }

            if (_presentation == PopoutPresentation.Focused)
                await EnsureFocusedBridgeAsync(core);

            // Registration awaits above may pump a close or a replacement initialization. Never
            // navigate from work that no longer owns this window's initialization generation.
            if (!IsPlayerInitializationCurrent(initializationGeneration)) return;
            core.Navigate(_currentUrl);
            if (_mode == PlaybackMode.Compact) _shellReadyTimer.Start();
            Log.Info($"Popout Player initialized (mode={_mode}, presentation={_presentation}).");
        }
        catch (Exception ex)
        {
            // EnsureCoreWebView2Async can finish by throwing after an intentional close. Closing is
            // already the user's answer; do not resurrect the window with a failure prompt.
            if (!IsPlayerInitializationCurrent(initializationGeneration)) return;
            Log.Error("Failed to initialize the Popout Player.", ex);
            Prompt.ShowInfo(this, "Video Popout", "PiPlay couldn't start the popout player.\n\n" + ex.Message);
            Close();
        }
    }

    // --- Navigation policy: YouTube only (REQ-NAV-02) ---

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) &&
            NavigationPolicy.IsAllowed(uri, NavigationSurface.Player))
        {
            _activeNavigationId = e.NavigationId;
            BeginNavigation();
            ResetPlaybackSamplingForNavigation();
            return;
        }

        e.Cancel = true;
        Log.Info($"Player navigation blocked, opening externally: {Log.RedactUrl(e.Uri)}");
        OpenExternal(e.Uri);
    }

    private void Core_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // URL-shape proxy (overhaul Task 3): WebView2 exposes no window-open disposition, so a
        // left-click on a recommendation and an explicit "open in new window" look identical. A
        // playable YouTube target stays in THIS player (ADR-0005: never a second window); anything
        // else opens in the system browser.
        e.Handled = true;
        if (!TryRetargetForNewWindow(e.Uri)) OpenExternal(e.Uri);
    }

    /// <summary>Internal for the WPF test lane (CoreWebView2 event args cannot be constructed).</summary>
    internal bool TryRetargetForNewWindow(string uri)
    {
        if (PopoutNavigationPolicy.DecideNewWindow(
                uri, out var target, allowPlaylistPages: _mode == PlaybackMode.Normal) != PopoutNewWindowAction.RetargetInPlace)
            return false;
        RetargetTo(target!);
        return true;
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
        var trimmed = title.Trim();
        const string suffix = " - YouTube";
        if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^suffix.Length].Trim();
        return trimmed;
    }

    internal void RetargetInPlace(
        YouTubeTarget target,
        bool topmost, bool fadeEnabled, PlacementData? bounds, PopoutPresentation presentation)
    {
        if (_closing) return;
        Topmost = topmost;
        SeedToggleChecked(PinToggle, topmost);
        UpdatePinAffordance(topmost);
        _returnState.Topmost = topmost;
        // The session Fade choice survives a retarget (review M-4): the resolved launch value may
        // only turn Fade OFF (a profile's explicit saved override, CHANGELOG 0.15.1); it must
        // never turn it back on behind the toggle the user turned off for this session. The
        // return state keeps recording the value actually in effect via SetFadeEnabled.
        if (!fadeEnabled) SetFadeEnabled(false);
        if (bounds is not null && new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero)
        {
            var minWidth = PlaybackModePolicy.MinWidthFor(_mode);
            var minHeight = PlaybackModePolicy.MinHeightFor(_mode);
            var safeBounds = PlacementMath.EnsureMinSize(PlacementMath.ForNextLaunch(bounds)!, minWidth, minHeight);
            WindowPlacementService.Restore(this, safeBounds);
            ApplyCornerModeToHwnd(forceRegionRefresh: true, applyDwmAttributes: false);
        }
        if (presentation != _presentation) _ = SetPresentationAsync(presentation);
        RetargetTo(target, profileSelection: true);
    }

    /// <summary>
    /// Move this player to a new target in place, in its CURRENT mode (compact shell rebuild or
    /// normal watch URL). All launch-time state that the navigation invalidates follows: the
    /// fallback target (the error bar must reopen the NEW video), the return video id, the
    /// timestamp (unknown until the new page/shell reports), the one-shot play nudge, and the
    /// compact ready-watchdog (a dead NEW shell must still surface the error bar).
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
        // The navigation tears down any fullscreen element with no exit event reaching a handler
        // that still believes the OLD page's element is up — drop the latch, keep the window state
        // (yanking the window around mid-retarget would be worse than staying expanded).
        _maximizedForFullScreenElement = false;
        _currentUrl = PlaybackModePolicy.BuildPopoutUrl(
            _mode, target, target.StartSeconds, WebViewEnvironmentService.ShellPlayerUrl);

        if (_mode == PlaybackMode.Compact)
        {
            HideShellError();
            // Re-arm the watchdog. A final state message from the dying old shell can stop it in
            // the brief window before the navigation commits — accepted residual: the failed-load
            // path in Core_NavigationCompleted still covers a shell that never comes up at all.
            _shellReadyTimer.Stop();
            _shellReadyTimer.Start();
        }

        Log.Info($"Popout retarget ({_mode}): {Log.RedactUrl(_currentUrl)}");
        Player.CoreWebView2?.Navigate(_currentUrl);
    }

    /// <summary>
    /// Track the CURRENT video for return (REQ-RETURN-01): YouTube SPA navigations and
    /// autoplay-advance never raise NavigationStarting, but Source follows them. The compact
    /// shell's piplay.local URL fails the YouTube host check, so this is naturally
    /// normal-page-only — compact tracking comes from shell state messages instead.
    /// </summary>
    private void Core_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        var source = Player.CoreWebView2?.Source;
        var previousVideo = _returnState.VideoId;
        if (_navCompleted) TrackReturnIdentity(source);
        if (!string.IsNullOrWhiteSpace(source)) _currentUrl = source;
        if (previousVideo != _returnState.VideoId && Player.CoreWebView2 is { } core)
        {
            // YouTube often updates its address before changing document.title on playlist Next.
            if (CleanStageTitle(core.DocumentTitle) == PopoutTitleText.Text) SetStageTitle(null);
            else UpdateStageTitleFromCore(core);
        }
    }

    /// <summary>Internal for the WPF test lane (CoreWebView2 event args cannot be constructed).</summary>
    internal void TrackReturnIdentity(string? source)
    {
        if (YouTubeUrlHelper.TryParse(source, out var t) && t.VideoId is not null)
        {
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
        if (_activeNavigationId != e.NavigationId ||
            !CompleteNavigation(_navigationGeneration, e.IsSuccess)) return;

        if (e.IsSuccess && _profilePlaylist is not null && Player.CoreWebView2 is { } core)
        {
            await StartRetargetedPlaylistAsync(() => core.Source,
                () => YouTubeDomBridge.ReadFirstPlaylistItemUrlAsync(core));
        }

        // A compact shell that failed to load outright can never message the host — surface the
        // error bar now instead of waiting out the watchdog (spec 10.3 / Q-6, Stage 4).
        if (_mode == PlaybackMode.Compact && !e.IsSuccess)
        {
            _shellReadyTimer.Stop();
            ShowShellError(PlayerShellErrorPolicy.ShellLoadFailedMessage);
        }
    }

    internal async Task StartRetargetedPlaylistAsync(Func<string?> source, Func<Task<string?>> readFirstItem)
    {
        if (_profilePlaylist is not { } playlist) return;
        var generation = _navigationGeneration;
        bool Current() => !_closing && generation == _navigationGeneration &&
            ReferenceEquals(playlist, _profilePlaylist) && PopoutTargetResolver.MatchesAddress(playlist, source());
        var item = await PopoutTargetResolver.ReadFirstPlaylistTargetAsync(playlist, readFirstItem, Current);
        if (!Current()) return;
        _profilePlaylist = null;
        if (item?.VideoId is not null) RetargetTo(item, profileSelection: true);
    }

    private int BeginNavigation()
    {
        if (_closing) return _navigationGeneration;
        // Any full navigation destroys the injected overlay. Restore native recovery chrome now;
        // only the new document's positive, source-gated handshake may hide it again.
        if (_focusedOverlayReady || _focusedSurfaceActive) ApplyFocusedSurfaceActive(false);
        SetStageTitle(null);
        _navigationGeneration++;
        _navCompleted = false;
        _syncTimer.Stop();
        return _navigationGeneration;
    }

    private bool CompleteNavigation(int generation, bool succeeded)
    {
        if (_closing || generation != _navigationGeneration) return false;

        _navCompleted = succeeded;
        if (!succeeded)
        {
            _syncTimer.Stop();
            return true;
        }

        if (Player.CoreWebView2 is { } core)
        {
            TrackReturnIdentity(core.Source);
            UpdateStageTitleFromCore(core);
        }

        // Normal mode polls the YouTube page DOM for the timestamp; compact mode reads it from the
        // shell bridge (IFrame API). A failed navigation never starts either source.
        if (PlaybackModePolicy.UsesDomSyncTimer(_mode) && !_syncTimer.IsEnabled) _syncTimer.Start();
        return true;
    }

    private void ResetPlaybackSamplingForNavigation()
    {
        _navCompleted = false;
        if (PlaybackModePolicy.UsesDomSyncTimer(_mode)) _syncTimer.Stop();
        ResetReturnMediaStateForNewTarget();
    }

    private void ResetReturnMediaStateForNewTarget()
    {
        _returnState.LastKnownSeconds = null;
        _returnState.Paused = null;
        _returnState.Volume = null;
        _returnState.Muted = null;
        _returnState.PlaybackRate = null;
    }

    // --- Compact shell bridge + error/fallback path (spec 10.3 / Q-6, Stage 4) ---

    private void ShellBridge_Ready(object? sender, EventArgs e) => _shellReadyTimer.Stop();

    private void ShellBridge_StateReceived(object? sender, InboundShellMessage state)
    {
        if (_mode != PlaybackMode.Compact) return;
        _shellReadyTimer.Stop();
        // Compact mode's source of truth for the return timestamp is the IFrame API, not the DOM.
        _returnState.LastKnownSeconds = state.CurrentTime;
        // Compact shell protocol does not currently report paused/volume/mute/rate; normal mode
        // captures those from the DOM bridge.
        // Protocol v3: the shell reports the CURRENT video (playlist auto-advance and in-iframe
        // clicks are invisible to the host). PlayerShellProtocol.Parse already rejected malformed
        // ids at the wire (the parse IS the trust boundary), so a non-empty value here is a
        // well-formed id; absent/invalid keeps the last-known id.
        if (!string.IsNullOrEmpty(state.VideoId)) _returnState.VideoId = state.VideoId;
        // A playing state proves recovery (e.g. a playlist auto-advanced past a dead entry) —
        // clear a showing error so the bar can't outlive the problem it reported.
        if (PlayerShellErrorPolicy.ShouldAutoDismiss(state.PlayerState)) HideShellError();
    }

    private void ShellBridge_ErrorReceived(object? sender, InboundShellMessage message)
    {
        if (_mode != PlaybackMode.Compact) return;
        _shellReadyTimer.Stop();
        ShowShellError(PlayerShellErrorPolicy.Describe(message.ErrorCode));
    }

    /// <summary>
    /// Map an allowlisted shell window-action request (spec 12.5 / docs/YouTube_Compliance.md) onto the EXISTING
    /// native handlers — the shell can ask for exactly what the chrome strip already does, never
    /// more. Off-allowlist actions were already dropped at the parse layer (they arrive as
    /// Unknown, which the bridge never surfaces), so this switch is the second of two gates.
    /// </summary>
    private void ShellBridge_RequestReceived(object? sender, InboundShellMessage message)
    {
        if (_mode != PlaybackMode.Compact) return;
        HandleWindowAction(message.Action);
    }

    private void PlayerFirstSurfaceBridge_ActionRequested(object? sender, string action)
    {
        if (_presentation != PopoutPresentation.Focused || !_focusedOverlayReady) return;
        var generation = _navigationGeneration;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!_closing && _focusedOverlayReady && generation == _navigationGeneration)
                HandleWindowAction(action);
        }));
    }

    private void PlayerFirstSurfaceBridge_ActiveChanged(bool active)
    {
        // Changing the WebView row while inside WebMessageReceived risks reentrancy. Until this
        // deferred positive handshake runs, the native strip remains the recovery surface.
        var generation = _navigationGeneration;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (generation == _navigationGeneration) ApplyFocusedSurfaceActive(active);
        }));
    }

    private void ApplyFocusedSurfaceActive(bool active)
    {
        if (_closing || (active && _presentation != PopoutPresentation.Focused)) return;
        _focusedOverlayReady = active;
        // Full-client Focused removes the native drag strip, so it is allowed only after both the
        // overlay and whole-surface drag bridges are live. Either failure keeps recovery chrome.
        _focusedSurfaceActive = active && _surfaceDragAvailable;
        if (_focusedSurfaceActive)
        {
            ChromeStrip.BeginAnimation(OpacityProperty, null);
            ChromeStrip.Visibility = Visibility.Collapsed;
            ChromeStrip.IsHitTestVisible = false;
            _controlsVisible = false;
        }
        else
        {
            ChromeStrip.BeginAnimation(OpacityProperty, null);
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

    private void SaveProfileButton_Click(object sender, RoutedEventArgs e) =>
        SaveProfileRequested?.Invoke(this, EventArgs.Empty);

    private void PresentationToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingToggleState) return;
        var next = PresentationToggle.IsChecked == true
            ? PopoutPresentation.Focused
            : PopoutPresentation.Standard;
        _ = SetPresentationAsync(next);
    }

    internal async Task SetPresentationAsync(PopoutPresentation next)
    {
        if (_closing) return;
        _presentation = next;
        UpdatePresentationAffordance();

        if (next == PopoutPresentation.Standard)
        {
            ApplyFocusedSurfaceActive(false);
            if (_playerFirstSurfaceBridge is not null)
                await _playerFirstSurfaceBridge.DeactivateLiveDocumentAsync();
            OnUserActivity();
            return;
        }

        CoreWebView2? core = null;
        try { core = Player.CoreWebView2; } catch { /* headless test lane */ }
        if (core is null) return;

        await EnsureFocusedBridgeAsync(core);
        if (!_closing && _presentation == PopoutPresentation.Focused && _playerFirstSurfaceBridge is { } bridge)
            await bridge.ActivateLiveDocumentAsync();
    }

    private async Task EnsureFocusedBridgeAsync(CoreWebView2 core)
    {
        if (_playerFirstSurfaceBridge is not null) return;
        await (_focusedBridgeSetup ??= CreateFocusedBridgeAsync(core));
        _focusedBridgeSetup = null;
    }

    private async Task CreateFocusedBridgeAsync(CoreWebView2 core)
    {
        try
        {
            var bridge = await PlayerFirstSurfaceBridge.CreateAsync(core, _accentColor, _fadeEnabled,
                (int)_idleTimer.Interval.TotalMilliseconds, Topmost, WindowState == WindowState.Maximized);
            if (_closing)
            {
                bridge.Dispose();
                return;
            }
            _playerFirstSurfaceBridge = bridge;
            bridge.ActionRequested += PlayerFirstSurfaceBridge_ActionRequested;
            bridge.ActiveChanged += PlayerFirstSurfaceBridge_ActiveChanged;
            if (_presentation == PopoutPresentation.Standard) await bridge.DeactivateLiveDocumentAsync();
        }
        catch (Exception ex) { Log.Error("Focused popout controls could not be initialized.", ex); }
    }

    private void UpdatePresentationAffordance()
    {
        var isFocused = _presentation == PopoutPresentation.Focused;
        SeedToggleChecked(PresentationToggle, isFocused);
        var label = isFocused ? "Switch to Standard view" : "Switch to Focused overlay";
        PresentationToggle.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(PresentationToggle, label);
    }

    /// <summary>Second host-side gate shared by both closed page protocols.</summary>
    private void HandleWindowAction(string? action)
    {
        switch (action)
        {
            case PlayerShellProtocol.ActionClose:
                // Deferred: Close() disposes the WebView2 in PlayerWindow_Closed, and this handler
                // runs inside CoreWebView2.WebMessageReceived — disposing the control inside its
                // own event callback is a documented WebView2 reentrancy hazard.
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_closing) Close();
                });
                break;
            case PlayerShellProtocol.ActionPinToggle:
                // The Checked/Unchecked handler owns the action now; the assignment drives it.
                PinToggle.IsChecked = PinToggle.IsChecked != true;
                break;
            case PlayerShellProtocol.ActionFullscreenToggle:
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
                    if (!_closing) _ = SetPresentationAsync(PopoutPresentation.Standard);
                });
                break;
        }
    }

    private void ShellReadyTimer_Tick(object? sender, EventArgs e)
    {
        _shellReadyTimer.Stop();
        if (_mode != PlaybackMode.Compact) return;
        ShowShellError(PlayerShellErrorPolicy.ReadyTimeoutMessage);
    }

    private void ShowShellError(string message)
    {
        ErrorText.Text = message;
        ErrorBar.Visibility = Visibility.Visible;
        // Redacted target only (spec 17): never the full query string.
        Log.Info($"Compact player error shown (\"{message}\") for {Log.RedactUrl(_currentUrl)}; " +
                 "normal-page fallback offered.");
    }

    private void HideShellError()
    {
        if (ErrorBar.Visibility == Visibility.Collapsed) return;
        ErrorBar.Visibility = Visibility.Collapsed;
    }

    private void FallbackButton_Click(object sender, RoutedEventArgs e) => FallBackToNormalPage();

    private void ErrorDismissButton_Click(object sender, RoutedEventArgs e) => HideShellError();

    /// <summary>
    /// The error bar's fallback action (Q-6): re-navigate this same window to the normal watch
    /// page for the same target at the best-known timestamp. In-place — closing instead would fire
    /// the return lifecycle (source resume / auto re-popout). From here the window IS a
    /// normal-mode player: the DOM sync timer becomes the one timestamp source, the shell bridge
    /// is disposed, and the minimum relaxes to the normal floor. One-way by design; saved mode
    /// preferences are untouched.
    /// </summary>
    private void FallBackToNormalPage()
    {
        if (_fellBack || _currentTarget is null || Player.CoreWebView2 is null) return;
        _fellBack = true;

        _shellReadyTimer.Stop();
        try { _shellBridge?.Dispose(); } catch { /* ignore */ }
        _shellBridge = null;

        _mode = PlaybackMode.Normal;
        MinWidth = PlaybackModePolicy.MinWidthFor(PlaybackMode.Normal);
        MinHeight = PlaybackModePolicy.MinHeightFor(PlaybackMode.Normal);
        // The mode gate makes further fullscreen-element events no-ops, so a latch set by the dying
        // shell could never clear — drop it (window state stays; the expand button is the exit).
        _maximizedForFullScreenElement = false;
        HideShellError();

        // A zero timestamp here means the shell never actually played (the usual fallback cause,
        // e.g. embedding disabled), so treat it as unknown and let BuildWatchUrl fall through to
        // the target's launch StartSeconds rather than restarting the video at 0:00.
        var seconds = _returnState.LastKnownSeconds is > 0 ? _returnState.LastKnownSeconds : null;
        _currentUrl = YouTubeUrlHelper.BuildWatchUrl(_currentTarget, seconds);
        Log.Info($"Compact fallback: reopening in normal page mode: {Log.RedactUrl(_currentUrl)}");
        Player.CoreWebView2.Navigate(_currentUrl);
    }

    // Test seams (WPF lane): drive the error/fallback path without a live WebView2 or shell.
    internal void HandleShellStateForTests(InboundShellMessage state) => ShellBridge_StateReceived(this, state);
    internal void HandleShellErrorForTests(InboundShellMessage message) => ShellBridge_ErrorReceived(this, message);
    internal void HandleShellLoadFailureForTests() => ShowShellError(PlayerShellErrorPolicy.ShellLoadFailedMessage);
    internal void RequestFallbackForTests() => FallBackToNormalPage();
    internal void HandleShellRequestForTests(InboundShellMessage message) => ShellBridge_RequestReceived(this, message);
    internal void HandleFocusedActionForTests(string action) => HandleWindowAction(action);
    internal bool IsErrorBarVisibleForTests => ErrorBar.Visibility == Visibility.Visible;
    internal string ErrorTextForTests => ErrorText.Text;

    // Retarget / return-state seams (overhaul Task 3, WPF lane).
    internal string CurrentUrlForTests => _currentUrl;
    internal string? CurrentFallbackVideoIdForTests => _currentTarget?.VideoId;
    internal string? ReturnVideoIdForTests => _returnState.VideoId;
    internal string? ReturnPlaylistIdForTests => _returnState.PlaylistId;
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
        if (core is null || !YouTubeUrlHelper.IsWatchUrl(core.Source)
            || !TryBeginSyncPoll(out var generation)) return;

        try
        {
            var state = await YouTubeDomBridge.ReadPlayerStateAsync(core);
            if (state is null || !IsSyncPollCurrent(generation) || _finalReturnPlaybackCaptured) return;

            // The popout is the active surface now: if it came up paused, nudge play once
            // (play() is an allowed control per spec 19). Best-effort; never forced again.
            // REQ-RETURN-07: a popout launched from a paused source is never auto-nudged.
            if (_nudgePlayOnInitialPause && !_nudgedPlay && state.Paused)
            {
                _nudgedPlay = true;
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

    internal async Task<PlayerReturnState> CaptureReturnStateNowAsync()
    {
        _finalReturnPlaybackCaptured = true;
        _syncTimer.Stop();
        await CaptureCurrentPlaybackStateAsync();
        CaptureReturnWindowState();
        return _returnState;
    }

    private async Task CaptureCurrentPlaybackStateAsync()
    {
        if (!PlaybackModePolicy.UsesDomSyncTimer(_mode) || Player.CoreWebView2 is not { } core) return;
        var generation = _navigationGeneration;
        var state = await YouTubeDomBridge.ReadPlayerStateAsync(core);
        if (!_closing && generation == _navigationGeneration && state is not null)
            ApplyReturnPlaybackState(state, core.Source);
    }

    internal void ApplyReturnPlaybackState(PlayerState state, string? liveSource)
    {
        // NavigationCompleted may still be pending when Bring video back samples the mounted video.
        if (!YouTubeUrlHelper.TryParse(state.DocumentUrl, out var target) || target.VideoId is null ||
            !PopoutTargetResolver.MatchesAddress(target, liveSource)) return;
        _returnState.VideoId = target.VideoId;
        _returnState.PlaylistId = target.PlaylistId;
        _returnState.LastKnownSeconds = state.CurrentTime;
        _returnState.Paused = state.Paused;
        _returnState.Volume = state.Volume;
        _returnState.Muted = state.Muted;
        _returnState.PlaybackRate = state.PlaybackRate;
    }

    private bool TryBeginSyncPoll(out int generation)
    {
        generation = _navigationGeneration;
        if (_closing || _syncTickInProgress || !_navCompleted) return false;
        _syncTickInProgress = true;
        return true;
    }

    private bool IsSyncPollCurrent(int generation) =>
        !_closing && _navCompleted && generation == _navigationGeneration;

    private void EndSyncPoll() => _syncTickInProgress = false;

    // --- Chrome ---

    // True while code seeds a toggle's IsChecked programmatically (ctor, retarget, affordance
    // refresh). Those assignments must not run the user-action handlers (review M-1).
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
    }

    private void UpdatePinAffordance(bool pinned)
    {
        var action = pinned ? "Unpin popout from top" : "Pin popout on top";
        PinToggle.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(PinToggle, action);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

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

    // --- Expand / restore (overhaul Task 4) ---

    private void ExpandButton_Click(object sender, RoutedEventArgs e) => ToggleExpandedState();

    /// <summary>
    /// The ONE expand path (Q-2): the native strip button and the shell's fullscreenToggle request
    /// land here. Maximize semantics are the decided full-monitor cover (owner decision 2026-06-10):
    /// BorderlessWindowHelper.EnableFullMonitorMaximize pins the maximized rect to the monitor, never
    /// the work area, and keeps it free of a window region. A user toggle clears the fullscreen-element
    /// latch: from here on the expansion is theirs, and an element exit must not undo it.
    /// </summary>
    private void ToggleExpandedState()
    {
        _maximizedForFullScreenElement = false;
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        HandleWindowStateChanged();
        // Any expand path counts as activity (adopted from the parallel b35c0dd landing): an
        // auto-hidden strip un-collapses, so the restore affordance is immediately reachable in
        // the new state instead of waiting for the top-edge reveal.
        OnUserActivity();
    }

    /// <summary>
    /// Runs on every StateChanged: any exit from Maximized — ours, or an OS path our toggles never
    /// see (Win+Down, aero snap) — invalidates the element-caused latch, because the expansion it
    /// described no longer exists. Without this, a stale latch survives an OS restore and the
    /// state machine lies until the next element event (review finding 2026-06-10).
    /// </summary>
    private void HandleWindowStateChanged()
    {
        if (WindowState != WindowState.Maximized) _maximizedForFullScreenElement = false;
        UpdateExpandAffordance();
        UpdatePopoutEdgeBorder();
        UpdatePlayerResizeInset();
        UpdatePlayerCanvasBackground();
        RefreshFocusedSurfaceAppearance();
    }

    /// <summary>Keep glyph and tooltip truthful in both states; the UIA name stays state-neutral
    /// ("Expand or restore popout", XamlInvariantTests pins it).</summary>
    private void UpdateExpandAffordance()
    {
        var maximized = WindowState == WindowState.Maximized;
        ExpandButton.Content = maximized ? GlyphRestore : GlyphMaximize;
        ExpandButton.ToolTip = maximized ? "Restore popout" : "Expand popout";
    }

    /// <summary>
    /// Secondary expand route (spec settled decision 14): a compact fullscreen ELEMENT (the
    /// shell's YouTube fullscreen button) expands the window; exiting restores it ONLY if the
    /// element caused the expansion. Gated on the LIVE mode — the compact→normal fallback flips
    /// <see cref="_mode"/> in place, and the normal watch page must not gain a fullscreen
    /// invariant (Popout Standard / Fullview Faded stay one path).
    /// </summary>
    private void ApplyFullScreenElementState(bool containsFullScreenElement)
    {
        if (_mode != PlaybackMode.Compact) return;
        if (containsFullScreenElement)
        {
            if (WindowState == WindowState.Maximized) return;   // already the user's posture
            _maximizedForFullScreenElement = true;
            WindowState = WindowState.Maximized;
            HandleWindowStateChanged();
            OnUserActivity();   // reveal the strip in the new state (see ToggleExpandedState)
        }
        else if (_maximizedForFullScreenElement)
        {
            _maximizedForFullScreenElement = false;
            if (WindowState != WindowState.Maximized) return;   // user already restored it
            WindowState = WindowState.Normal;
            HandleWindowStateChanged();
            OnUserActivity();
        }
    }

    /// <summary>Esc restores an expanded popout (Task 4 reversibility). Only reachable while WPF
    /// owns focus — keys pressed inside the WebView2 child stay in the browser.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape && TryRestoreFromEscape()) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    private bool TryRestoreFromEscape()
    {
        if (WindowState != WindowState.Maximized) return false;
        _maximizedForFullScreenElement = false;
        WindowState = WindowState.Normal;
        HandleWindowStateChanged();
        OnUserActivity();
        return true;
    }

    // Expand/restore seams (WPF lane): KeyEventArgs needs a PresentationSource and fullscreen
    // element events need a live CoreWebView2, neither of which exists for an unshown window —
    // and unshown windows receive no StateChanged, so the OS path is driven directly.
    internal void ApplyFullScreenElementStateForTests(bool contains) => ApplyFullScreenElementState(contains);
    internal bool HandleEscapeForTests() => TryRestoreFromEscape();
    internal void HandleWindowStateChangedForTests() => HandleWindowStateChanged();
    internal bool IsMaximizedForFullScreenElementForTests => _maximizedForFullScreenElement;
    internal string ExpandGlyphForTests => (string)ExpandButton.Content;
    internal string ExpandToolTipForTests => (string)ExpandButton.ToolTip;

    // --- Controls fade (spec 7.1) ---

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void FadeToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingToggleState) return;
        SetFadeEnabled(FadeToggle.IsChecked == true);
    }

    private void SetFadeEnabled(bool enabled)
    {
        _fadeEnabled = enabled;
        SeedToggleChecked(FadeToggle, enabled);
        _returnState.FadeEnabled = _fadeEnabled;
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

    internal void ApplyAppearance(string? accentColor, int fadeIdleDelayMs, bool stripAutoHide = false)
    {
        ApplyAccentVisuals(accentColor);
        _idleTimer.Interval = TimeSpan.FromMilliseconds(
            PlayerAppearancePolicy.NormalizeFadeIdleDelayMs(fadeIdleDelayMs));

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
        // One theme accent drives both Popout Pin and Popout Fade (overhaul Task 10); the brush is
        // shared (frozen) across the toggles.
        _accentColor = ThemeCatalog.NormalizeAccentColor(accentColor);
        var accentBrush = ResolveAccentBrush(_accentColor);
        ToggleAccent.SetCheckedBrush(PinToggle, accentBrush);
        ToggleAccent.SetCheckedBrush(FadeToggle, accentBrush);
        ToggleAccent.SetCheckedBrush(PresentationToggle, accentBrush);
        UpdatePopoutEdgeBorder();
    }

    private void RefreshFocusedSurfaceAppearance() =>
        _playerFirstSurfaceBridge?.ApplyAppearance(
            _accentColor, _fadeEnabled, (int)_idleTimer.Interval.TotalMilliseconds, Topmost,
            WindowState == WindowState.Maximized);

    private static Brush ResolveAccentBrush(string? accentColor)
    {
        var surface = Application.Current.TryFindResource("SurfaceHover") as SolidColorBrush;
        return surface is null
            ? ThemeColors.Brush(accentColor)
            : ThemeColors.ContrastBrush(accentColor, surface.Color);
    }

    /// <summary>True when the effective idle opacity is a step below the active level, so the
    /// window has an idle dip to ease to. Independent of <see cref="_fadeEnabled"/> (review M-4):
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
            ShowControls(); // disabling fade restores the MVP "always visible" behavior immediately
            ExitWindowOpacityIdle();
            // Fade off keeps the idle timer armed for whole-window opacity only (review M-4): with a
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
            RestartIdleTimer();   // opacity-only idleness keeps running with Fade off (review M-4)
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
        if (ChromeStrip.IsMouseOver) return;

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
    }

    private void RestartIdleTimer()
    {
        _idleTimer.Stop();
        _idleTimer.Start();
    }

    private void IdleTimer_Tick(object? sender, EventArgs e)
    {
        _idleTimer.Stop();
        // Activity WPF couldn't see: the probe watches the WebView2 area (no WPF mouse events
        // there — Stage 0 spike finding). Recent in-window movement means not idle — re-arm.
        // This feeds the ONE idleness definition, holding up both the strip and the window
        // opacity. The probe only runs while idle opacity is configured, so default-look fade
        // behavior is untouched.
        if (_opacityHoverPoll.IsEnabled && _lastInWindowCursorMoveMs >= 0 &&
            Environment.TickCount64 - _lastInWindowCursorMoveMs < _idleTimer.Interval.TotalMilliseconds)
        {
            RestartIdleTimer();
            return;
        }
        if (FadePolicy.ShouldHide(_fadeEnabled, ChromeStrip.IsMouseOver, _isDragging, idleElapsed: true))
        {
            HideControls();
            // Window opacity idles on the SAME tick with the SAME inputs (one idleness definition,
            // spec 7.1–7.3).
            EnterWindowOpacityIdle();
        }
        else if (!_fadeEnabled && HasIdleOpacityDip())
        {
            // Fade off: the strip stays visible, but a configured idle dip still eases in (M-4).
            EnterWindowOpacityIdle();
        }
        else if (_fadeEnabled)
        {
            // Something is still holding controls up (pointer over the strip / mid-drag); re-arm.
            RestartIdleTimer();
        }
    }

    // --- Whole-window opacity (spec 7.3, Phase 4) ---

    internal (double Constant, double Idle) WindowOpacityLevelsForTests => (_constantWindowOpacity, _idleWindowOpacity);
    internal bool IsWindowOpacityIdleForTests => _windowOpacityIdle;
    internal bool IsOpacityHoverPollRunningForTests => _opacityHoverPoll.IsEnabled;
    internal bool IsPointerLeaveTimerRunningForTests => _pointerLeaveTimer.IsEnabled;
    internal void SchedulePointerLeaveHideForTests() => SchedulePointerLeaveHide();
    internal void TriggerPointerLeaveTickForTests() => PointerLeaveTimer_Tick(null, EventArgs.Empty);
    internal void SetPresentationForTests(PopoutPresentation presentation) => _ = SetPresentationAsync(presentation);
    internal void EnterWindowOpacityIdleForTests() => EnterWindowOpacityIdle();
    internal void OnUserActivityForTests() => OnUserActivity();
    internal void TriggerIdleTickForTests() => IdleTimer_Tick(null, EventArgs.Empty);
    internal bool FadeEnabledForTests => _fadeEnabled;
    internal bool ReturnFadeEnabledForTests => _returnState.FadeEnabled;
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
        if (!BrowserFailurePolicy.IsPageGone(kind)) return;

        if (!BrowserFailurePolicy.RequiresBrowserRebuild(kind))
        {
            // One automatic reload only: a renderer that crashes again on reload must not loop
            // crash -> reload -> crash for as long as the Popout stays open. After that, WebView2's
            // own crash page stays and the user decides.
            if (_renderRecoveryAttempts > 0)
            {
                Log.Error("Popout render process failed again after its automatic reload; leaving the crash page.");
                return;
            }
            _renderRecoveryAttempts++;
            _renderRecoveryUrl = _currentUrl;
            try { Player.CoreWebView2?.Navigate(_renderRecoveryUrl); }
            catch (Exception ex) { Log.Error("Popout render-process recovery navigation failed.", ex); }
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
            // Previewing a new ACTIVE level must be visible on an idle Popout too (review M-4):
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

    private void SurfaceDragBridge_AvailabilityChanged(bool available)
    {
        if (_closing) return;
        _surfaceDragAvailable = available;
        // Focused may hide its native recovery strip only when both page capabilities are live for
        // this exact document. A failed/rotating drag token immediately restores the strip.
        if (_presentation == PopoutPresentation.Focused)
            ApplyFocusedSurfaceActive(_focusedOverlayReady);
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
    internal PopoutPresentation PresentationForTests => _presentation;
    internal bool IsFocusedSurfaceActiveForTests => _focusedSurfaceActive;
    internal void ApplyFocusedSurfaceActiveForTests(bool active)
    {
        _surfaceDragAvailable = true;
        ApplyFocusedSurfaceActive(active);
    }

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
            WindowOpacityApplier.SetBorderColor(hwnd, suppress: true); // P1 borderless: no Win11 frame hairline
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
        if (!moved) return;
        _lastInWindowCursorMoveMs = Environment.TickCount64;

        // Top-edge band reveals a collapsed strip (spec 7.2: hover restores full chrome), keeping
        // the outermost 6 DIP resize rim free of reveal-induced jumps (POP-02).
        if (!_focusedSurfaceActive && _stripAutoHide &&
            p.Y >= BorderlessResizeHitTestPolicy.CollapsedResizeInsetDip &&
            p.Y <= FadePolicy.TopEdgeRevealBandDip &&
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
        if (_focusedSurfaceActive) return;
        // Keyboard focus inside the strip wins over auto-hide (review §4 row A4): collapsing the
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
        ChromeStrip.IsHitTestVisible = false;
        // Strip auto-hide (Phase 4): once fully faded, also height-collapse so the video fills
        // the window; the top-edge hover band or any reveal path restores the row.
        if (_stripAutoHide) ChromeStrip.Visibility = Visibility.Collapsed;
        UpdatePopoutEdgeBorder();
        UpdatePlayerResizeInset();
        UpdatePlayerCanvasBackground();
    }

    /// <summary>True while keyboard focus sits on any element inside the compact strip (review
    /// §4 row A4): the strip must not collapse or stop taking input out from under that focus.</summary>
    private bool KeyboardFocusWithinChromeStrip() =>
        Keyboard.FocusedElement is DependencyObject focused && ChromeStrip.IsAncestorOf(focused);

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
        _shellReadyTimer.Stop();
        _opacityHoverPoll.Stop();
        _returnState.Topmost = Topmost;
        _returnState.FadeEnabled = _fadeEnabled;
        // ForNextLaunch (overhaul Task 4): closing expanded must not make the NEXT popout launch
        // expanded — the capture keeps the prior normal bounds and drops only the maximized flag.
        _returnState.Placement = PlacementMath.ForNextLaunch(WindowPlacementService.TryCapture(this));
    }

    private void PlayerWindow_Closed(object? sender, EventArgs e)
    {
        _closed = true;
        try { _surfaceDragBridge?.Dispose(); } catch { /* ignore */ }
        try { _playerFirstSurfaceBridge?.Dispose(); } catch { /* ignore */ }
        try { _shellBridge?.Dispose(); } catch { /* ignore */ }
        try { Player.Dispose(); } catch { /* ignore */ }

        PlayerClosed?.Invoke(this, _returnState);
        Log.Info($"Popout Player closed; lastKnownSeconds=" +
                 $"{(_returnState.LastKnownSeconds?.ToString() ?? "unknown")}.");
    }

    private static void OpenExternal(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Failed to open an external link.", ex); }
    }
}
