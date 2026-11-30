using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Wpf)]
public class SettingsWindowAppearanceTests : IDisposable
{
    [Fact]
    public void SettingsWindow_reflects_and_updates_theme_and_accent_input() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "soft-glass", accentColor: "#38D996",
            fadeDelayPreset: "long");

        Assert.Equal("soft-glass", w.ThemeId);
        Assert.Equal("#38D996", w.AccentColor);
        Assert.Equal("long", w.FadeDelayPreset);
        Assert.True(((ToggleButton)w.FindName("ThemeSoftGlassPreset")!).IsChecked);
        Assert.Equal("#38D996", ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor);
        Assert.True(((ToggleButton)w.FindName("FadeDelayLongPreset")!).IsChecked);

        // Use the soft-glass default so the Sharp Dark switch below exercises the preset-default path.
        ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor = "#9E84F0";
        ((ToggleButton)w.FindName("FadeDelayShortPreset")!).IsChecked = true;

        Assert.True(w.AppearanceChanged);
        Assert.Equal("#9E84F0", w.AccentColor);
        Assert.Equal("short", w.FadeDelayPreset);
        Assert.Equal("#9E84F0", ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor);
        Assert.True(((ToggleButton)w.FindName("FadeDelayShortPreset")!).IsChecked);

        ((ToggleButton)w.FindName("ThemeSharpDarkPreset")!).IsChecked = true;
        Assert.Equal("sharp-dark", w.ThemeId);
        Assert.Equal(ThemeCatalog.DefaultAccentColor, w.AccentColor);
        Assert.Equal(ThemeCatalog.DefaultAccentColor, ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor);
    });

    [Fact]
    public void SettingsWindow_reflects_and_updates_corner_style() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, cornerStyle: "round");
        Assert.Equal("round", w.CornerStyle);
        Assert.True(((ToggleButton)w.FindName("CornerStyleRoundChip")!).IsChecked);
        Assert.Equal("theme", new SettingsWindow(isBrowserReady: true, cornerStyle: "bogus").CornerStyle);

        ((ToggleButton)w.FindName("CornerStyleSquareChip")!).IsChecked = true;
        Assert.True(w.AppearanceChanged);
        Assert.Equal("square", w.CornerStyle);
        Assert.True(((ToggleButton)w.FindName("CornerStyleSquareChip")!).IsChecked);
        Assert.False(((ToggleButton)w.FindName("CornerStyleRoundChip")!).IsChecked);
    });

    [Fact]
    public void SettingsWindow_preset_click_adopts_the_preset_defaults() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "sharp-dark",
            accentColor: ThemeCatalog.DefaultAccentColor,
            fadeDelayPreset: "short", activeOpacityOverride: 1.0, idleOpacityOverride: 1.0,
            stripAutoHideOverride: true, cornerStyle: "square");
        var previews = 0;
        w.ThemePreviewChanged += () => previews++;

        ((ToggleButton)w.FindName("ThemeSoftGlassPreset")!).IsChecked = true;

        var preset = ThemeCatalog.PresetFor("soft-glass");
        Assert.Equal(1, previews);
        Assert.Equal("soft-glass", w.ThemeId);
        Assert.Equal(preset.DefaultAccentColor, w.AccentColor);
        Assert.Equal(ThemeCatalog.DefaultCornerStyle, w.CornerStyle);
        Assert.True(((ToggleButton)w.FindName("CornerStyleThemeChip")!).IsChecked);
        Assert.Equal(preset.DefaultFadeDelayPreset, w.FadeDelayPreset);
        Assert.Null(w.StripAutoHideOverride);
        Assert.Null(w.ActiveOpacityOverride);
        Assert.Null(w.IdleOpacityOverride);
        Assert.Equal(preset.DefaultStripAutoHide, w.StripAutoHide);
        Assert.Equal(preset.DefaultStripAutoHide, ((ToggleButton)w.FindName("StripAutoHideToggle")!).IsChecked);
        Assert.Equal(preset.DefaultActiveWindowOpacity, w.EffectiveActiveOpacity);
        Assert.Equal(preset.DefaultIdleWindowOpacity, w.IdleWindowOpacity);
        Assert.Equal(Math.Round(Math.Max(preset.DefaultActiveWindowOpacity, WindowOpacityPolicy.UiFloor) * 100.0),
            ((Slider)w.FindName("ActiveOpacitySlider")!).Value);
        Assert.True(w.AppearanceChanged);
    });

    [Fact]
    public void SettingsWindow_accent_only_change_keeps_behavior_on_preset_defaults() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);

        ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor = "#FFC857";

        Assert.True(w.AppearanceChanged);
        Assert.Null(w.ActiveOpacityOverride);
        Assert.Null(w.IdleOpacityOverride);
        Assert.Null(w.StripAutoHideOverride);

        ((Slider)w.FindName("IdleOpacitySlider")!).Value = 70;
        Assert.Equal(0.7, w.IdleOpacityOverride);
        Assert.Null(w.ActiveOpacityOverride);
        Assert.Null(w.StripAutoHideOverride);
    });

    [Fact]
    public void SettingsWindow_preset_click_preserves_a_custom_accent() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "sharp-dark", accentColor: "#FFC857");

        ((ToggleButton)w.FindName("ThemeSoftGlassPreset")!).IsChecked = true;

        Assert.Equal("soft-glass", w.ThemeId);
        Assert.Equal("#FFC857", w.AccentColor);
        Assert.Equal("#FFC857", ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor);
    });

    [Fact]
    public void SettingsWindow_preset_click_preserves_a_profile_owned_accent_even_when_it_matches_the_old_default() =>
        StaTestThread.Invoke(() =>
        {
            var w = new SettingsWindow(
                isBrowserReady: true,
                themeId: "sharp-dark",
                accentColor: ThemeCatalog.DefaultAccentColor,
                accentFollowsThemePreset: false);

((ToggleButton)w.FindName("ThemeSoftGlassPreset")!).IsChecked = true;

            Assert.Equal("soft-glass", w.ThemeId);
            Assert.Equal(ThemeCatalog.DefaultAccentColor, w.AccentColor);
            Assert.Equal(ThemeCatalog.DefaultAccentColor,
                ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor);
        });

    [Fact]
    public void SettingsWindow_previews_accent_live_and_gates_done() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        Assert.False(w.AppearanceChanged);
        string? preview = null;
        w.AccentPreviewChanged += hex => preview = hex;

        var picker = (AccentColorPicker)w.FindName("AccentPicker")!;
        picker.SelectedColor = "#A78BFA";

        Assert.Equal("#A78BFA", preview);
        Assert.True(w.AppearanceChanged);
        Assert.Equal("#A78BFA", w.AccentColor);
        Assert.True(((Button)w.FindName("DoneButton")!).IsEnabled);

        picker.SelectedColor = "#787878";
        Assert.True(((Button)w.FindName("DoneButton")!).IsEnabled);
        Assert.Equal("#787878", preview);

        picker.SelectedColor = "not-a-color";
        Assert.False(((Button)w.FindName("DoneButton")!).IsEnabled);
        Assert.Equal("#787878", preview);
    });

    [Fact]
    public void SettingsWindow_done_button_is_the_primary_confirm() => StaTestThread.Invoke(() =>
    {
        var done = (Button)new SettingsWindow(isBrowserReady: true).FindName("DoneButton")!;
        Assert.Equal("Done", (string)done.Content);
        Assert.Same(Application.Current.FindResource("AccentButton"), done.Style);
        Assert.Equal("Done", System.Windows.Automation.AutomationProperties.GetName(done));
        Assert.True(done.IsDefault);
    });

    [Fact]
    public void SettingsWindow_done_button_dismisses_the_dialog() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true) { Opacity = 0, ShowActivated = false };
        var closed = false;
        w.Closed += (_, _) => closed = true;
        try
        {
            w.Show();
            ((AccentColorPicker)w.FindName("AccentPicker")!).SelectedColor = "#FFC857";
            Assert.True(w.AppearanceChanged);

            ((Button)w.FindName("DoneButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(closed, "Clicking Done must dismiss the Settings dialog.");
        }
        finally
        {
            if (w.IsVisible) w.Close();
        }
    });

    [Fact]
    public void SettingsWindow_reclicking_the_selected_theme_card_keeps_overrides() => StaTestThread.Invoke(() =>
    {
        // Review M-9: a re-click of the already-selected card must not discard explicit overrides.
        var w = new SettingsWindow(isBrowserReady: true, themeId: "minimal", fadeDelayPreset: "short",
            stripAutoHideOverride: false);
        var previews = 0;
        w.ThemePreviewChanged += () => previews++;
        var card = (ToggleButton)w.FindName("ThemeMinimalPreset")!;

        card.IsChecked = false;   // a mouse click on the checked card unchecks it first
        card.IsChecked = true;    // the re-check is the re-click

        Assert.Equal(0, previews);
        Assert.Equal("minimal", w.ThemeId);
        Assert.Equal("short", w.FadeDelayPreset);   // the override, not Minimal's own default
        Assert.False(w.StripAutoHideOverride!.Value);
        Assert.False(w.AppearanceChanged);
    });

    [Fact]
    public void SettingsWindow_focused_default_disables_the_strip_controls_with_a_reason() => StaTestThread.Invoke(() =>
    {
        // Review M-6: with the Focused overlay as the default, the strip controls have nothing to act on.
        var w = new SettingsWindow(isBrowserReady: true, focusedPresentation: true);

        Assert.False(((ToggleButton)w.FindName("FadeDelayShortPreset")!).IsEnabled);
        Assert.False(((ToggleButton)w.FindName("FadeDelayNormalPreset")!).IsEnabled);
        Assert.False(((ToggleButton)w.FindName("FadeDelayLongPreset")!).IsEnabled);
        Assert.False(((ToggleButton)w.FindName("StripAutoHideToggle")!).IsEnabled);
        var hint = (TextBlock)w.FindName("FocusedOverlayHintText")!;
        Assert.Equal(Visibility.Visible, hint.Visibility);
        Assert.Contains("overlay controls", hint.Text);

        ((ToggleButton)w.FindName("FocusedOverlayToggle")!).IsChecked = false;
        Assert.True(((ToggleButton)w.FindName("FadeDelayNormalPreset")!).IsEnabled);
        Assert.True(((ToggleButton)w.FindName("StripAutoHideToggle")!).IsEnabled);
        Assert.Equal(Visibility.Collapsed, hint.Visibility);
    });

    [Fact]
    public void AccentColorPicker_use_nearest_readable_recovers_after_invalid_rgb_input_and_keeps_readability_row_layout_stable() =>
        StaTestThread.Invoke(() =>
        {
            var w = new SettingsWindow(isBrowserReady: true, accentColor: "#38D996");
            var picker = (AccentColorPicker)w.FindName("AccentPicker")!;
            var rInput = (TextBox)picker.FindName("RInput")!;
            var readabilityRow = (FrameworkElement)picker.FindName("ReadabilityRow")!;
            var warning = (TextBlock)picker.FindName("ReadabilityWarning")!;
            var recoverBtn = (Button)picker.FindName("UseNearestReadableButton")!;

            // When valid, ReadabilityRow collapses (review L-35: Hidden kept 28 blank DIP reserved).
            Assert.Equal(Visibility.Collapsed, readabilityRow.Visibility);

            // Typing an out-of-range RGB value marks the picker unreadable with the RGB-specific hint,
            // while SelectedColor remains "#38D996".
            rInput.Text = "999";
            Assert.Equal(Visibility.Visible, readabilityRow.Visibility);
            Assert.Equal("Enter RGB values from 0 to 255.", warning.Text);
            Assert.False(((Button)w.FindName("DoneButton")!).IsEnabled);

            // Clicking "Use nearest valid color" recovers even though SelectedColor is already "#38D996".
            recoverBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(Visibility.Collapsed, readabilityRow.Visibility);
            Assert.Equal("56", rInput.Text);
            Assert.True(((Button)w.FindName("DoneButton")!).IsEnabled);
        });

    [Fact]
    public void SettingsWindow_theme_preset_cards_preserve_distinct_preview_backgrounds_when_checked() =>
        StaTestThread.Invoke(() =>
        {
            var w = new SettingsWindow(isBrowserReady: true, themeId: "minimal");
            var sharpCard = (ToggleButton)w.FindName("ThemeSharpDarkPreset")!;
            var minimalCard = (ToggleButton)w.FindName("ThemeMinimalPreset")!;
            var glassCard = (ToggleButton)w.FindName("ThemeSoftGlassPreset")!;

            Assert.Same(w.FindResource("ThemeCardToggle"), sharpCard.Style);
            Assert.Same(w.FindResource("ThemeCardToggle"), minimalCard.Style);
            Assert.Same(w.FindResource("ThemeCardToggle"), glassCard.Style);

            sharpCard.ApplyTemplate();
            minimalCard.ApplyTemplate();
            glassCard.ApplyTemplate();
            var sharpBd = (Border)sharpCard.Template.FindName("bd", sharpCard)!;
            var minimalBd = (Border)minimalCard.Template.FindName("bd", minimalCard)!;
            var glassBd = (Border)glassCard.Template.FindName("bd", glassCard)!;

            // Each checked card previews its own preset's base surface, read from the catalog rather
            // than from a second copy of the palette.
            void AssertCardVisuals(ToggleButton card, Border checkedBd)
            {
                var presetId = (string)card.Tag;
                var surface = ThemeCatalog.PresetFor(presetId).Palette.SurfaceBase;
                Assert.Equal(ThemeColors.ParseColor(surface), ((System.Windows.Media.SolidColorBrush)checkedBd.Background).Color);
                Assert.Same(Application.Current.FindResource("AccentBorder"), checkedBd.BorderBrush);
            }

            Assert.True(minimalCard.IsChecked);
            AssertCardVisuals(minimalCard, minimalBd);

            sharpCard.IsChecked = true;
            Assert.True(sharpCard.IsChecked);
            AssertCardVisuals(sharpCard, sharpBd);

            glassCard.IsChecked = true;
            Assert.True(glassCard.IsChecked);
            AssertCardVisuals(glassCard, glassBd);
        });

    [Fact]
    public void SettingsWindow_tabs_switch_sections_and_reset_preset_clears_overrides() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "minimal",
            fadeDelayPreset: "short", activeOpacityOverride: 0.65, idleOpacityOverride: 0.55,
            stripAutoHideOverride: false, cornerStyle: "square");

        var appearanceTab = (ToggleButton)w.FindName("AppearanceTabButton")!;
        var stageTab = (ToggleButton)w.FindName("StageTabButton")!;
        var privacyTab = (ToggleButton)w.FindName("PrivacyTabButton")!;
        var appearancePanel = (UIElement)w.FindName("AppearanceSectionPanel")!;
        var stagePanel = (UIElement)w.FindName("AdvancedSectionPanel")!;
        var privacyPanel = (UIElement)w.FindName("PrivacySectionPanel")!;

        Assert.True(appearanceTab.IsChecked);
        Assert.Equal(Visibility.Visible, appearancePanel.Visibility);
        Assert.Equal(Visibility.Collapsed, stagePanel.Visibility);

        stageTab.IsChecked = true;
        Assert.True(stageTab.IsChecked);
        Assert.Equal(Visibility.Visible, stagePanel.Visibility);
        Assert.Equal(Visibility.Collapsed, appearancePanel.Visibility);

        privacyTab.IsChecked = true;
        Assert.True(privacyTab.IsChecked);
        Assert.Equal(Visibility.Visible, privacyPanel.Visibility);
        Assert.Equal(Visibility.Collapsed, stagePanel.Visibility);
        AssertEveryControlBelongsToASection(w);

        ((Button)w.FindName("ResetPresetDefaultsButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Null(w.StripAutoHideOverride);
        Assert.Null(w.ActiveOpacityOverride);
        Assert.Null(w.IdleOpacityOverride);
        Assert.Equal(ThemeCatalog.DefaultCornerStyle, w.CornerStyle);
    });

    // Which tab owns which setting is an owner decision (three tabs: Appearance, Popout, Privacy).
    // Pinned by containment in the tab's own panel, so moving a control is a deliberate edit here.
    [Theory]
    [InlineData("ThemeSharpDarkPreset", "AppearanceSectionPanel")]
    [InlineData("ThemeMinimalPreset", "AppearanceSectionPanel")]
    [InlineData("ThemeSoftGlassPreset", "AppearanceSectionPanel")]
    [InlineData("AccentPicker", "AppearanceSectionPanel")]
    [InlineData("AccentIntensitySlider", "AppearanceSectionPanel")]
    [InlineData("CornerStyleThemeChip", "AppearanceSectionPanel")]
    [InlineData("CornerStyleSquareChip", "AppearanceSectionPanel")]
    [InlineData("CornerStyleRoundChip", "AppearanceSectionPanel")]
    [InlineData("FadeDelayShortPreset", "AdvancedSectionPanel")]
    [InlineData("FadeDelayNormalPreset", "AdvancedSectionPanel")]
    [InlineData("FadeDelayLongPreset", "AdvancedSectionPanel")]
    [InlineData("StripAutoHideToggle", "AdvancedSectionPanel")]
    [InlineData("FocusedOverlayToggle", "AdvancedSectionPanel")]
    [InlineData("ActiveOpacitySlider", "AdvancedSectionPanel")]
    [InlineData("IdleOpacitySlider", "AdvancedSectionPanel")]
    [InlineData("ResetAppStateButton", "PrivacySectionPanel")]
    [InlineData("ClearBrowserDataButton", "PrivacySectionPanel")]
    public void Settings_controls_live_on_the_tab_that_owns_them(string controlName, string panelName) =>
        StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var control = w.FindName(controlName) as FrameworkElement;
        Assert.True(control is not null, $"no control named '{controlName}' on the Settings window.");
        var scroll = (FrameworkElement)w.FindName("SettingsScroll")!;

        Assert.Equal(panelName, SectionOf(control, scroll)?.Name);
    });

    // A control outside every section panel would be on screen under each tab yet belong to none,
    // so the tab that owns it cannot say what it is for.
    private static void AssertEveryControlBelongsToASection(SettingsWindow w)
    {
        var scroll = (FrameworkElement)w.FindName("SettingsScroll")!;
        var owners = Descendants(scroll)
            .Where(e => e is System.Windows.Controls.Primitives.ButtonBase or Slider)
            .Select(control => (Control: (FrameworkElement)control, Section: SectionOf(control, scroll)))
            .ToList();
        Assert.NotEmpty(owners);
        Assert.All(owners, entry =>
            Assert.True(entry.Section is not null,
                $"{entry.Control.GetType().Name} '{entry.Control.Name}' sits inside no section."));
        // Every section has something to show, or its tab would open on an empty page.
        var sections = Descendants(scroll)
            .OfType<FrameworkElement>()
            .Where(e => e.Name.EndsWith("SectionPanel"))
            .ToList();
        Assert.Equal(sections.Count, owners.Select(entry => entry.Section).Distinct().Count());
    }

    private static FrameworkElement? SectionOf(DependencyObject element, FrameworkElement stop)
    {
        for (var e = LogicalTreeHelper.GetParent(element); e is not null && e != stop; e = LogicalTreeHelper.GetParent(e))
        {
            if (e is FrameworkElement fe && fe.Name.EndsWith("SectionPanel")) return fe;
        }
        return null;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
