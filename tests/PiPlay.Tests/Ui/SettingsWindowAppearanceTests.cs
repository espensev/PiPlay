using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        Assert.Equal("Done", AutomationProperties.GetName(done));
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

    [Theory]
    [InlineData(false, null, "Right after the pointer leaves, or after this long when it rests inside")]
    [InlineData(false, false, "The bar still fades, but keeps its space above the video")]
    [InlineData(true, null, "Focused has no top bar. Its buttons hide after this long")]
    [InlineData(true, false, "Focused has no top bar. Its buttons hide after this long")]
    public void SettingsWindow_says_what_the_top_bar_will_do(bool focused, bool? hide, string line) =>
        StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, focusedPresentation: focused, stripAutoHideOverride: hide);
        var toggle = (ToggleButton)w.FindName("StripAutoHideToggle")!;

        Assert.Equal(line, ((TextBlock)w.FindName("TopBarHintText")!).Text);
        Assert.Equal("Hide the top bar", AutomationProperties.GetName(toggle));
        Assert.Equal(line, AutomationProperties.GetHelpText(toggle));
        Assert.Equal(!focused, toggle.IsEnabled);
        // The delay also times the Focused view's buttons.
        foreach (var name in new[] { "FadeDelayShortPreset", "FadeDelayNormalPreset", "FadeDelayLongPreset" })
            Assert.True(((RadioButton)w.FindName(name)!).IsEnabled, name);
        Assert.False(w.AppearanceChanged);
    });

    [Fact]
    public void SettingsWindow_top_bar_line_follows_the_view_the_switch_and_the_theme() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "minimal", stripAutoHideOverride: false);
        var line = (TextBlock)w.FindName("TopBarHintText")!;
        var toggle = (ToggleButton)w.FindName("StripAutoHideToggle")!;

        Assert.True(((RadioButton)w.FindName("FadeDelayNormalPreset")!).IsChecked);
        ((RadioButton)w.FindName("FocusedViewCard")!).IsChecked = true;
        Assert.True(w.FocusedPresentation);
        Assert.False(toggle.IsEnabled);
        Assert.StartsWith("Focused has no top bar", line.Text);

        ((RadioButton)w.FindName("StandardViewCard")!).IsChecked = true;
        Assert.False(w.FocusedPresentation);
        Assert.True(toggle.IsEnabled);
        Assert.StartsWith("The bar still fades", line.Text);

        toggle.IsChecked = true;
        Assert.StartsWith("Right after", line.Text);
        toggle.IsChecked = false;
        Assert.StartsWith("The bar still fades", line.Text);

        // A theme switch turns the bar's hiding back on without a click on the switch.
        ((RadioButton)w.FindName("ThemeSharpDarkPreset")!).IsChecked = true;
        Assert.StartsWith("Right after", line.Text);
    });

    [Theory]
    [InlineData("sharp-dark", "Sharp Dark, Solid, tight corners")]
    [InlineData("minimal", "Minimal, 94% solid, soft corners")]
    [InlineData("soft-glass", "Soft Glass, 82% solid, round corners")]
    public void A_theme_card_reads_as_its_name_and_its_line(string themeId, string description) =>
        StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var card = Card(w, themeId);

        Assert.Equal(description, AutomationProperties.GetName(card));
        var shown = ((ThemeCardContent)card.Content).Children.OfType<TextBlock>().Select(t => t.Text);
        Assert.Equal(description, string.Join(", ", shown));
    });

    [Fact]
    public void A_theme_cards_line_follows_the_presets_own_values()
    {
        var changed = ThemeCatalog.PresetFor("sharp-dark") with
        {
            DefaultActiveWindowOpacity = 0.6,
            Radii = ThemeCatalog.PresetFor("soft-glass").Radii,
        };

        Assert.Equal("60% solid, round corners", ThemeCardContent.Summary(changed));
    }

    // Painted pixels, so a picture drawn with another theme's colors, corners or opacity fails.
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void A_theme_cards_picture_wears_that_themes_surfaces_accent_corners_and_opacity(string themeId) =>
        StaTestThread.Invoke(() =>
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        var card = new ThemeCardContent { ThemeId = themeId, Width = 140 };
        card.Measure(new Size(140, 200));
        card.Arrange(new Rect(0, 0, 140, 200));
        card.UpdateLayout();
        var picture = (FrameworkElement)card.Children[0];
        var bitmap = new RenderTargetBitmap(140, 74, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);

        Color Pixel(int x, int y)
        {
            var bgra = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), bgra, 4, 0);
            return Color.FromRgb(bgra[2], bgra[1], bgra[0]);
        }
        var stripes = new[] { "TextSecondary", "BorderStrong" }
            .Select(key => ((SolidColorBrush)Application.Current.FindResource(key)).Color).ToArray();
        // The surface at the preset's opacity, over either stripe or the seam between them.
        void AssertPaints(string hex, int x, int y)
        {
            var color = ThemeColors.ParseColor(hex);
            var actual = Pixel(x, y);
            var opacity = preset.DefaultActiveWindowOpacity;
            foreach (var channel in new Func<Color, byte>[] { c => c.R, c => c.G, c => c.B })
            {
                var own = opacity * channel(color);
                var behind = stripes.Select(stripe => (1 - opacity) * channel(stripe)).ToArray();
                Assert.InRange(channel(actual), own + behind.Min() - 3, own + behind.Max() + 3);
            }
        }

        // The window sits at 10,8: its top bar, the accent button in it and the body below.
        AssertPaints(preset.Palette.SurfaceBase, 70, 15);
        AssertPaints(preset.DefaultAccentColor, 110, 17);
        AssertPaints(preset.Palette.AppBackground, 70, 29);

        // Inside the window's corner: covered when the corner is tight, stripes when it is round.
        var corner = Pixel(11, 9);
        var cornerIsWindow = corner.R < 60 && corner.G < 60 && corner.B < 70;
        Assert.Equal(preset.Radii.PopoutFrame <= 4, cornerIsWindow);
    });

    [Fact]
    public void SettingsWindow_names_the_edited_color_only_when_it_is_a_profiles() => StaTestThread.Invoke(() =>
    {
        TextBlock Line(bool followsTheme, string context) => (TextBlock)new SettingsWindow(isBrowserReady: true,
            accentEditContext: context, accentFollowsThemePreset: followsTheme).FindName("AccentTargetText")!;

        Assert.Equal(Visibility.Collapsed, Line(true, "Editing the app accent.").Visibility);
        var profile = Line(false, "Editing the color for profile Mix.");
        Assert.Equal(Visibility.Visible, profile.Visibility);
        Assert.Equal("Editing the color for profile Mix.", profile.Text);
    });

    [Theory]
    [InlineData("AppearanceTabButton", "StageTabButton", "PrivacyTabButton")]
    [InlineData("ThemeSharpDarkPreset", "ThemeMinimalPreset", "ThemeSoftGlassPreset")]
    [InlineData("StandardViewCard", "FocusedViewCard", null)]
    [InlineData("CornerStyleThemeChip", "CornerStyleSquareChip", "CornerStyleRoundChip")]
    [InlineData("FadeDelayNormalPreset", "FadeDelayShortPreset", "FadeDelayLongPreset")]
    public void Each_set_of_choices_is_one_tab_stop_its_arrows_move_through(string chosen, string other, string? third) =>
        StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var choices = new[] { chosen, other, third }.OfType<string>()
            .Select(name => (RadioButton)w.FindName(name)!).ToList();

        DependencyObject row = choices[0];
        while (!ChoiceRow.GetIsActive(row)) row = LogicalTreeHelper.GetParent(row);
        var content = (FrameworkElement)w.Content;
        foreach (var panel in new[] { "AdvancedSectionPanel", "PrivacySectionPanel" })
            ((UIElement)w.FindName(panel)!).Visibility = Visibility.Visible;
        content.Measure(new Size(540, 2000));
        content.Arrange(new Rect(0, 0, 540, 2000));
        content.UpdateLayout();
        ((FrameworkElement)row).RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

        Assert.Equal(choices.Select(c => c.IsChecked == true), choices.Select(c => c.IsTabStop));
        Assert.Single(choices, c => c.IsTabStop);
        var start = choices.Single(c => c.IsTabStop);
        var next = ChoiceRow.Next(row, start, 1);
        Assert.Contains(next, choices);
        Assert.NotSame(start, next);
    });

    [Theory]
    [InlineData("appearance", Visibility.Visible)]
    [InlineData("stage", Visibility.Visible)]
    [InlineData("privacy", Visibility.Collapsed)]
    public void Reset_to_theme_defaults_stays_away_from_Reset_app_state(string tab, Visibility expected) =>
        StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        w.SelectSettingsTab("privacy");
        w.SelectSettingsTab(tab);

        Assert.Equal(expected, ((Button)w.FindName("ResetPresetDefaultsButton")!).Visibility);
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

            // When valid, ReadabilityRow collapses (Hidden would keep 28 blank DIP reserved).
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
    [InlineData("StandardViewCard", "AdvancedSectionPanel")]
    [InlineData("FocusedViewCard", "AdvancedSectionPanel")]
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

    private static RadioButton Card(SettingsWindow w, string themeId) => (RadioButton)w.FindName(themeId switch
    {
        "sharp-dark" => "ThemeSharpDarkPreset",
        "minimal" => "ThemeMinimalPreset",
        _ => "ThemeSoftGlassPreset",
    })!;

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
