using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PiPlay.Controls;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay;

/// <summary>The action the user confirmed in the Settings window, read by MainWindow after close.</summary>
internal enum PrivacyAction { None, ResetAppState, ClearBrowserData }

/// <summary>
/// Themed Settings window (spec 12) with three tabs: Appearance, Popout and Privacy. It previews
/// appearance changes live, confirms a privacy action, records <see cref="RequestedAction"/> and closes — it performs no app/WebView work itself
/// (MainWindow does, after the modal closes). Visible wording is sourced from
/// <see cref="PrivacyService"/> so the UI and the tested constants cannot drift.
/// </summary>
public partial class SettingsWindow : Window
{
    internal PrivacyAction RequestedAction { get; private set; } = PrivacyAction.None;

    /// <summary>True when any persisted player preference changed on any tab, so MainWindow knows to persist and re-apply on close.</summary>
    internal bool AppearanceChanged { get; private set; }

    /// <summary>The selected theme preset id and the single accent hex the picker drives.</summary>
    internal string ThemeId { get; private set; }
    internal string AccentColor { get; private set; }

    /// <summary>Corner profile override (docs/Theme_Preset_Differences.md): "theme" follows the preset; the other
    /// styles swap the whole radius + native-corner profile.</summary>
    internal string CornerStyle { get; private set; }

    /// <summary>The fade-delay preset key ("short"/"normal"/"long"); persisted once, as the key.</summary>
    internal string FadeDelayPreset { get; private set; }

    /// <summary>Whether new Popout Players use the optional media-first Focused presentation.</summary>
    internal bool FocusedPresentation { get; private set; }

    /// <summary>Nullable behavior OVERRIDES: null = follow the selected
    /// preset's default. Only touching a behavior control (or a persisted override seeded into
    /// the ctor) makes a value explicit — an accent-only apply keeps nulls null, so the user
    /// keeps following future preset behavior defaults.</summary>
    internal double? ActiveOpacityOverride { get; private set; }

    /// <inheritdoc cref="ActiveOpacityOverride"/>
    internal double? IdleOpacityOverride { get; private set; }

    /// <inheritdoc cref="ActiveOpacityOverride"/>
    internal bool? StripAutoHideOverride { get; private set; }

    /// <summary>The EFFECTIVE levels (override ?? preset default): what the sliders display
    /// and the live preview sends.</summary>
    internal double EffectiveActiveOpacity => WindowOpacityPolicy.Normalize(
        ActiveOpacityOverride ?? ThemeCatalog.PresetFor(ThemeId).DefaultActiveWindowOpacity);

    /// <inheritdoc cref="EffectiveActiveOpacity"/>
    internal double IdleWindowOpacity => WindowOpacityPolicy.Normalize(
        IdleOpacityOverride ?? ThemeCatalog.PresetFor(ThemeId).DefaultIdleWindowOpacity);

    /// <inheritdoc cref="EffectiveActiveOpacity"/>
    internal bool StripAutoHide =>
        StripAutoHideOverride ?? ThemeCatalog.PresetFor(ThemeId).DefaultStripAutoHide;

    /// <summary>Raised on every opacity slider move so MainWindow can live-preview the levels on
    /// the open popout (spec 7.3 / docs/Theme_Preset_Differences.md). Args: (constant, idle).</summary>
    internal event Action<double, double>? OpacityPreviewChanged;
    internal event Action<string>? AccentPreviewChanged;

    /// <summary>Raised after a preset/corner selection so MainWindow can preview the complete shared
    /// resource set while retaining ownership of the transaction and cancel/revert path.</summary>
    internal event Action? ThemePreviewChanged;

    /// <summary>Raised on every accent-intensity slider move so MainWindow can live-preview how far the
    /// accent reaches into the chrome. Arg: the 0–100 intensity.</summary>
    internal event Action<int>? AccentIntensityPreviewChanged;

    /// <summary>How far the accent reaches into the chrome (0–100). Committed by Done.</summary>
    internal int AccentIntensity { get; private set; } = ThemeCatalog.DefaultAccentIntensity;

    /// <summary>What a theme card sets besides the accent. A null override follows the theme.</summary>
    private sealed record ThemeAdjustments(
        string CornerStyle, string FadeDelayPreset, bool? StripAutoHide, double? ActiveOpacity, double? IdleOpacity)
    {
        public static ThemeAdjustments DefaultsOf(ThemePreset preset) =>
            new(ThemeCatalog.DefaultCornerStyle, preset.DefaultFadeDelayPreset, null, null, null);
    }

    // Each theme as it was last left. Arrow keys choose a theme as they pass, so passing one and
    // coming back must not cost the user their adjustments.
    private readonly Dictionary<string, ThemeAdjustments> _leftThemes = new();

    // True from construction until the ctor has seeded the sliders: Slider coerces Value to its
    // Minimum during InitializeComponent, which fires ValueChanged before our values are in.
    private bool _seedingOpacitySliders = true;
    private bool _seedingAccentPicker = true;
    private bool _seedingAccentIntensity = true;
    private readonly bool _accentFollowsThemePreset;

    public SettingsWindow(
        bool isBrowserReady,
        string? clearBrowserDataUnavailableHint = null,
        string? themeId = ThemeCatalog.DefaultThemeId,
        string? accentColor = ThemeCatalog.DefaultAccentColor,
        string? fadeDelayPreset = null,
        double? activeOpacityOverride = null,
        double? idleOpacityOverride = null,
        bool? stripAutoHideOverride = null,
        string? cornerStyle = ThemeCatalog.DefaultCornerStyle,
        string? accentEditContext = null,
        int? accentIntensity = null,
        bool accentFollowsThemePreset = true,
        bool focusedPresentation = false)
    {
        _accentFollowsThemePreset = accentFollowsThemePreset;
        InitializeComponent();
        var launchHeight = Height;
        ApplyInitialBounds();
        foreach (var card in new[] { ThemeSharpDarkPreset, ThemeMinimalPreset, ThemeSoftGlassPreset })
            AutomationProperties.SetName(card, ((ThemeCardContent)card.Content).Description);
        // The dialog wears the theme/override corner shape itself, and re-applies it on chip
        // clicks — instant feedback for the corner-style row (docs/Theme_Preset_Differences.md).
        SourceInitialized += (_, _) =>
        {
            if (Owner is not null) WindowPlacementService.SkipFancyZonesMoveOnOpening(this);
            ApplyOwnCornerMode();
        };
        // Owner is assigned after construction. Let WPF finish CenterOwner before clamping.
        Loaded += (_, _) => WindowPlacementService.PlaceSettings(this, launchHeight);
        // An arrow key there only changes the tab, so nothing is set by accident.
        Loaded += (_, _) => AppearanceTabButton.Focus();

        ThemeId = ThemeCatalog.NormalizeThemeId(themeId);
        AccentColor = ThemeCatalog.NormalizeAccentColor(accentColor);
        AccentPicker.SelectedColor = AccentColor;
        AccentPicker.PreviewColorChanged += AccentPicker_PreviewColorChanged;
        _seedingAccentPicker = false;
        // Only a profile's color needs saying: it is not the color the user would expect to edit.
        if (!accentFollowsThemePreset && !string.IsNullOrWhiteSpace(accentEditContext))
        {
            AccentTargetText.Text = accentEditContext;
            AccentTargetText.Visibility = Visibility.Visible;
        }

        AccentIntensity = ThemeCatalog.NormalizeAccentIntensity(accentIntensity);
        AccentIntensitySlider.Value = AccentIntensity;
        _seedingAccentIntensity = false;
        UpdateAccentIntensityValueText();

        CornerStyle = ThemeCatalog.NormalizeCornerStyle(cornerStyle);
        FadeDelayPreset = ThemeCatalog.NormalizeFadeDelayPreset(fadeDelayPreset);
        FocusedPresentation = focusedPresentation;
        (FocusedPresentation ? FocusedViewCard : StandardViewCard).IsChecked = true;
        StripAutoHideOverride = stripAutoHideOverride;
        StripAutoHideToggle.IsChecked = StripAutoHide;

        // A hand-edited sub-floor override (the spec 7.3 explicit unlock) is preserved exactly
        // until the user moves that slider: the DISPLAY clamps to the 45% floor, the stored
        // override doesn't.
        ActiveOpacityOverride = NormalizeOverride(activeOpacityOverride);
        IdleOpacityOverride = NormalizeOverride(idleOpacityOverride);
        ActiveOpacitySlider.Value = DisplayPercent(EffectiveActiveOpacity);
        IdleOpacitySlider.Value = DisplayPercent(IdleWindowOpacity);
        _seedingOpacitySliders = false;
        UpdateOpacityValueTexts();
        ApplyAppearanceSelections();
        UpdateTopBarControls();

        ResetDescriptionText.Text = PrivacyService.ResetDescription;
        ResetAppStateButton.Content = PrivacyService.ResetActionLabel;
        ClearDescriptionText.Text = PrivacyService.ClearDescription;
        ClearBrowserDataButton.Content = PrivacyService.ClearActionLabel;

        _seedingToggles = false;   // ctor seeding complete; Checked/Unchecked act from here on

        SetClearBrowserDataAvailability(isBrowserReady, clearBrowserDataUnavailableHint);
    }

    /// <summary>
    /// Refresh the destructive action while this modal dialog remains open. A timed-out clear may
    /// finish in the background; terminal success or failure makes retry available without forcing
    /// the user to close and reopen Settings.
    /// </summary>
    internal void SetClearBrowserDataAvailability(
        bool isBrowserReady,
        string? clearBrowserDataUnavailableHint = null)
    {
        // Only the Clear action needs a live browser; Reset never does. When it is disabled,
        // explain why (and let the tooltip show on the disabled control).
        var canClearBrowserData = isBrowserReady && string.IsNullOrEmpty(clearBrowserDataUnavailableHint);
        if (!canClearBrowserData && ClearBrowserDataButton.IsKeyboardFocused) ResetAppStateButton.Focus();
        ClearBrowserDataButton.IsEnabled = canClearBrowserData;
        if (canClearBrowserData)
        {
            ClearBrowserDataButton.ToolTip = null;
        }
        else
        {
            ClearBrowserDataButton.ToolTip = clearBrowserDataUnavailableHint
                ?? PrivacyService.ClearNotReadyHint;
            ToolTipService.SetShowOnDisabled(ClearBrowserDataButton, true);
        }
    }

    /// <summary>
    /// Without a usable owner HWND the launch height clamps to the primary work area less a margin, so the border never
    /// touches the taskbar and shorter displays get the scroll instead of clipping. The floor
    /// keeps the dialog usable if a misreported work area ever comes back tiny.
    /// </summary>
    private void ApplyInitialBounds()
    {
        MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 48);
        Height = Math.Min(Height, MaxHeight);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => DismissWithoutApplying();

    // The footer "Done" is the visible affirmative commit path. Title-bar close/Esc dismisses so
    // MainWindow can revert any live accent preview.
    private void DoneButton_Click(object sender, RoutedEventArgs e) => CompleteDialog();

    private void DismissWithoutApplying()
    {
        Close();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        Prompt.IgnoreHeld(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DismissWithoutApplying();
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    // True while code seeds toggle IsChecked values programmatically (ctor, preset adoption,
    // ApplyAppearanceSelections). Those assignments must not run the user-action handlers
    // Lives from construction until the ctor finishes its seeding, and is re-armed
    // around every later programmatic selection refresh.
    private bool _seedingToggles = true;

    private void SeedToggleChecked(ToggleButton toggle, bool value)
    {
        _seedingToggles = true;
        toggle.IsChecked = value;
        _seedingToggles = false;
    }

    private void ThemePreset_Checked(object sender, RoutedEventArgs e)
    {
        if (_seedingToggles) return;
        var previousPreset = ThemeCatalog.PresetFor(ThemeId);
        var clickedPresetId = ThemeCatalog.NormalizeThemeId(((FrameworkElement)sender).Tag as string);
        // A re-click of the already-selected card must not discard the user's overrides.
        if (string.Equals(clickedPresetId, ThemeId, StringComparison.OrdinalIgnoreCase)) return;
        _leftThemes[ThemeId] = new(
            CornerStyle, FadeDelayPreset, StripAutoHideOverride, ActiveOpacityOverride, IdleOpacityOverride);
        ThemeId = clickedPresetId;
        // A theme not visited yet starts from its own defaults (docs/Theme_Preset_Differences.md) — fade
        // delay, top-bar auto-hide, opacity levels, and theme-owned corners. The controls below
        // can then fine-tune each one; manual changes after this click are overrides. A GLOBAL accent
        // follows the docs/Theme_Preset_Differences.md switch rule (custom values survive). A profile-owned accent is always
        // explicit, even if its bytes equal the old preset default, so a preset switch never rewrites it.
        var preset = ThemeCatalog.PresetFor(ThemeId);
        if (_accentFollowsThemePreset)
            AccentColor = ThemeCatalog.AccentForThemeSwitch(AccentColor, previousPreset, preset);
        ApplyToControls(_leftThemes.GetValueOrDefault(ThemeId) ?? ThemeAdjustments.DefaultsOf(preset));
    }

    /// <summary>
    /// Writes a theme's adjustments into the appearance controls. A null override means "follow the
    /// preset", so later manual changes register as overrides again. The seeding guards wrap the
    /// programmatic control updates so they cannot re-create overrides or re-fire the preview events;
    /// the explicit preview invoke still shows the theme's translucency before close.
    /// </summary>
    private void ApplyToControls(ThemeAdjustments adjustments)
    {
        CornerStyle = adjustments.CornerStyle;
        FadeDelayPreset = adjustments.FadeDelayPreset;
        StripAutoHideOverride = adjustments.StripAutoHide;
        ActiveOpacityOverride = adjustments.ActiveOpacity;
        IdleOpacityOverride = adjustments.IdleOpacity;
        _seedingAccentPicker = true;
        AccentPicker.SelectedColor = AccentColor;
        _seedingAccentPicker = false;
        SeedToggleChecked(StripAutoHideToggle, StripAutoHide);
        UpdateTopBarControls();
        _seedingOpacitySliders = true;
        ActiveOpacitySlider.Value = DisplayPercent(EffectiveActiveOpacity);
        IdleOpacitySlider.Value = DisplayPercent(IdleWindowOpacity);
        _seedingOpacitySliders = false;
        UpdateOpacityValueTexts();
        AppearanceChanged = true;
        ApplyAppearanceSelections();
        ApplyOwnCornerMode();
        OpacityPreviewChanged?.Invoke(EffectiveActiveOpacity, IdleWindowOpacity);
        ThemePreviewChanged?.Invoke();
    }

    private void AccentPicker_PreviewColorChanged(string hex)
    {
        if (_seedingAccentPicker) return;
        AccentColor = ThemeCatalog.NormalizeAccentColor(hex);
        AppearanceChanged = true;
        AccentPreviewChanged?.Invoke(AccentColor);
    }

    private void CornerStyle_Checked(object sender, RoutedEventArgs e)
    {
        if (_seedingToggles) return;
        CornerStyle = ThemeCatalog.NormalizeCornerStyle(((FrameworkElement)sender).Tag as string);
        AppearanceChanged = true;
        ApplyAppearanceSelections();
        ApplyOwnCornerMode();
        ThemePreviewChanged?.Invoke();
    }

    private void SettingsTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_seedingToggles) return;
        // A screen reader chooses a tab without the keyboard, which would be left on what is hidden now.
        if (SettingsScroll.IsKeyboardFocusWithin || ResetPresetDefaultsButton.IsKeyboardFocused) ((UIElement)sender).Focus();
        var tab = (((FrameworkElement)sender).Tag as string) ?? "appearance";
        SelectSettingsTab(tab);
    }

    internal void SelectSettingsTab(string tab)
    {
        // Checked-only wiring (single-choice group): re-checking the sibling tabs is a programmatic
        // selection refresh, guarded so it cannot recurse through their Checked handlers.
        SeedToggleChecked(AppearanceTabButton, tab == "appearance");
        SeedToggleChecked(StageTabButton, tab == "stage");
        SeedToggleChecked(PrivacyTabButton, tab == "privacy");

        AppearanceSectionPanel.Visibility = tab == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        AdvancedSectionPanel.Visibility = tab == "stage" ? Visibility.Visible : Visibility.Collapsed;
        PrivacySectionPanel.Visibility = tab == "privacy" ? Visibility.Visible : Visibility.Collapsed;
        // On Privacy it would sit next to "Reset app state", which is something else entirely.
        ResetPresetDefaultsButton.Visibility = tab == "privacy" ? Visibility.Collapsed : Visibility.Visible;
        SettingsScroll.ScrollToTop();
    }

    private void ResetPresetDefaultsButton_Click(object sender, RoutedEventArgs e)
    {
        var preset = ThemeCatalog.PresetFor(ThemeId);
        if (_accentFollowsThemePreset)
            AccentColor = ThemeCatalog.NormalizeAccentColor(preset.DefaultAccentColor);
        AccentIntensity = ThemeCatalog.DefaultAccentIntensity;
        _seedingAccentIntensity = true;
        AccentIntensitySlider.Value = AccentIntensity;
        _seedingAccentIntensity = false;
        UpdateAccentIntensityValueText();
        ApplyToControls(ThemeAdjustments.DefaultsOf(preset));
    }

    private void PopoutView_Checked(object sender, RoutedEventArgs e)
    {
        if (_seedingToggles) return;
        FocusedPresentation = ReferenceEquals(sender, FocusedViewCard);
        AppearanceChanged = true;
        if (StripAutoHideToggle.IsKeyboardFocused) ((UIElement)sender).Focus();
        UpdateTopBarControls();
    }

    /// <summary>Focused has no top bar, so there is nothing to switch. The hide delay stays: it also
    /// times the Focused view's buttons.</summary>
    private void UpdateTopBarControls()
    {
        StripAutoHideToggle.IsEnabled = !FocusedPresentation;
        TopBarHintText.Text = FocusedPresentation
            ? "Focused has no top bar. Its buttons hide after this long"
            : StripAutoHide
                ? "Right after the pointer leaves, or after this long when it rests inside"
                : "The bar still fades, but keeps its space above the video";
        AutomationProperties.SetHelpText(StripAutoHideToggle, TopBarHintText.Text);
    }

    /// <summary>The dialog's own native corner shape follows the pending theme/override selection.</summary>
    private void ApplyOwnCornerMode()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;   // SourceInitialized applies the initial state
        WindowOpacityApplier.SetCornerMode(hwnd,
            ThemeCatalog.DwmCornersFor(ThemeCatalog.PresetFor(ThemeId), CornerStyle));
        WindowOpacityApplier.SetBorderColor(hwnd, suppress: true);   // Borderless: no Win11 DWM frame hairline
    }

    private void FadeDelay_Checked(object sender, RoutedEventArgs e)
    {
        if (_seedingToggles) return;
        var tag = ((FrameworkElement)sender).Tag as string;
        if (int.TryParse(tag, out var delay))
        {
            FadeDelayPreset = PlayerAppearancePolicy.FadeDelayOptions
                .FirstOrDefault(o => o.Milliseconds == delay)?.Key
                ?? ThemeCatalog.DefaultFadeDelayPreset;
            AppearanceChanged = true;
        }
        ApplyAppearanceSelections();
    }

    private void StripAutoHideToggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_seedingToggles) return;
        StripAutoHideOverride = StripAutoHideToggle.IsChecked == true;
        AppearanceChanged = true;
        UpdateTopBarControls();
    }

    private static double DisplayPercent(double level) =>
        Math.Round(Math.Max(level, WindowOpacityPolicy.UiFloor) * 100.0);

    private static double? NormalizeOverride(double? value) =>
        WindowOpacityPolicy.NormalizeOptional(value);   // invalid input = no override, follow the preset

    private void AccentIntensitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seedingAccentIntensity) return;
        AccentIntensity = ThemeCatalog.NormalizeAccentIntensity((int)Math.Round(AccentIntensitySlider.Value));
        AppearanceChanged = true;
        UpdateAccentIntensityValueText();
        AccentIntensityPreviewChanged?.Invoke(AccentIntensity);
    }

    private void UpdateAccentIntensityValueText() =>
        AccentIntensityValueText.Text = AccentIntensity == 0
            ? "Off"
            : $"{AccentIntensity}%";

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seedingOpacitySliders) return;
        // Back on the theme's own value it follows the theme again.
        static double? Choice(double percent, double themes) =>
            Math.Round(percent) == DisplayPercent(themes) ? null : Math.Round(percent) / 100.0;
        var preset = ThemeCatalog.PresetFor(ThemeId);
        if (ReferenceEquals(sender, ActiveOpacitySlider))
            ActiveOpacityOverride = Choice(e.NewValue, preset.DefaultActiveWindowOpacity);
        else IdleOpacityOverride = Choice(e.NewValue, preset.DefaultIdleWindowOpacity);
        AppearanceChanged = true;
        UpdateOpacityValueTexts();
        OpacityPreviewChanged?.Invoke(EffectiveActiveOpacity, IdleWindowOpacity);
    }

    private void UpdateOpacityValueTexts()
    {
        ActiveOpacityValueText.Text = $"{Math.Round(ActiveOpacitySlider.Value)}%";
        IdleOpacityValueText.Text = $"{Math.Round(IdleOpacitySlider.Value)}%";

        var applies = WindowOpacityPolicy.Effective(isIdle: true, EffectiveActiveOpacity, IdleWindowOpacity);
        var line = applies < IdleWindowOpacity
            ? $"When idle it stays at {Math.Round(applies * 100)}%, never more solid than in use"
            : string.Empty;
        // Said when it begins, not again with every step of the slider.
        var begins = IdleOpacityNote.Text.Length == 0 && line.Length > 0;
        IdleOpacityNote.Text = line;
        AutomationProperties.SetHelpText(IdleOpacitySlider, line);
        if (begins && IsLoaded) Prompt.Announce(IdleOpacityNote);
    }

    private void ResetAppStateButton_Click(object sender, RoutedEventArgs e) =>
        Ask(PrivacyAction.ResetAppState, PrivacyService.ResetConfirmTitle, PrivacyService.ResetConfirmBody,
            PrivacyService.ResetConfirmButton);

    private void ClearBrowserDataButton_Click(object sender, RoutedEventArgs e)
    {
        Ask(PrivacyAction.ClearBrowserData, PrivacyService.ClearConfirmTitle, PrivacyService.ClearConfirmBody,
            PrivacyService.ClearConfirmButton);
        // MainWindow can have switched it off behind the question. Off, it cannot take the keyboard back.
        if (IsActive && !ClearBrowserDataButton.IsEnabled) ResetAppStateButton.Focus();
    }

    // Both delete something for good, so both confirm as destructive.
    private void Ask(PrivacyAction action, string title, string body, string confirm)
    {
        // A screen reader can press a button again behind the open question.
        if (OwnedWindows.Count > 0 || !Prompt.AskConfirm(this, title, body, confirm, danger: true)) return;
        RequestedAction = action;
        CompleteDialog();
    }

    private void ApplyAppearanceSelections()
    {
        // Guarded: these are selection REFRESHES (ctor seeding, another chip in the same
        // single-choice group acting). They must not re-run the Checked handlers.
        _seedingToggles = true;
        SelectByTag(ThemeId, ThemeSharpDarkPreset, ThemeMinimalPreset, ThemeSoftGlassPreset);
        SelectByTag(CornerStyle, CornerStyleThemeChip, CornerStyleSquareChip, CornerStyleRoundChip);
        SelectDelay(ThemeCatalog.FadeDelayMillisecondsForPreset(FadeDelayPreset),
            FadeDelayShortPreset, FadeDelayNormalPreset, FadeDelayLongPreset);
        _seedingToggles = false;
    }

    private static void SelectByTag(string selected, params ToggleButton[] buttons)
    {
        foreach (var button in buttons)
        {
            button.IsChecked = string.Equals(button.Tag as string, selected, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void SelectDelay(int selected, params ToggleButton[] buttons)
    {
        foreach (var button in buttons)
        {
            var matches = int.TryParse(button.Tag as string, out var delay) && delay == selected;
            button.IsChecked = matches;
        }
    }

    private void CompleteDialog()
    {
        try
        {
            DialogResult = true;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }
}
