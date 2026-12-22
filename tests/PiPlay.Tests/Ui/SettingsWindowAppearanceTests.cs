using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Models;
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

        // A click leaves a checked card checked. Code can still check it again, which must change nothing.
        card.IsChecked = false;
        card.IsChecked = true;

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

    /// <summary>Settings in a window that never shows, and its tabs as another program meets them: through
    /// Windows' own UI Automation.</summary>
    private static (SettingsWindow Window, HwndSource Source, AutomationElement Strip, List<AutomationElement> Tabs) TabsFromOutside()
    {
        SettingsWindow w = null!;
        HwndSource source = null!;
        StaTestThread.Invoke(() =>
        {
            w = new SettingsWindow(isBrowserReady: true);
            var content = (Visual)w.Content;
            w.Content = null;
            source = UiInput.Hidden(content);
        });
        static PropertyCondition Is(ControlType type) => new(AutomationElement.ControlTypeProperty, type);
        var strip = AutomationElement.FromHandle(source.Handle).FindFirst(TreeScope.Descendants, Is(ControlType.Tab));
        return (w, source, strip, [.. strip.FindAll(TreeScope.Children, Is(ControlType.TabItem)).Cast<AutomationElement>()]);
    }

    private static SelectionItemPattern Choice(AutomationElement tab) =>
        (SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern);

    [Fact]
    public void A_screen_reader_meets_tabs_and_not_radio_buttons()
    {
        var (w, source, strip, tabs) = TabsFromOutside();

        Assert.Equal(["Appearance", "Popout", "Privacy"], tabs.Select(t => t.Current.Name));   // the role says "tab"
        Assert.Equal([1, 2, 3], tabs.Select(t => (int)t.GetCurrentPropertyValue(AutomationElement.PositionInSetProperty)));
        Assert.All(tabs, t => Assert.Equal(3, (int)t.GetCurrentPropertyValue(AutomationElement.SizeOfSetProperty)));

        Choice(tabs[1]).Select();

        Assert.Equal([false, true, false], tabs.Select(t => Choice(t).Current.IsSelected));
        Assert.Equal([tabs[1]], ((SelectionPattern)strip.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection());
        Assert.Equal(strip, Choice(tabs[1]).Current.SelectionContainer);
        Assert.Throws<InvalidOperationException>(() => Choice(tabs[1]).RemoveFromSelection());
        Assert.Throws<InvalidOperationException>(() => Choice(tabs[2]).AddToSelection());
        StaTestThread.Invoke(() =>
        {
            Assert.Equal(Visibility.Visible, ((UIElement)w.FindName("AdvancedSectionPanel")!).Visibility);
            source.Dispose();
        });
    }

    [Fact]
    public void Arrow_keys_walk_through_the_tabs_and_a_screen_reader_follows()
    {
        var (w, source, strip, tabs) = TabsFromOutside();
        string[] buttons = ["AppearanceTabButton", "StageTabButton", "PrivacyTabButton"];
        string[] panels = ["AppearanceSectionPanel", "AdvancedSectionPanel", "PrivacySectionPanel"];
        var at = 0;
        foreach (var (key, next) in new[]
        {
            (Key.Right, 1), (Key.Down, 2), (Key.Right, 0), (Key.Left, 2), (Key.Up, 1), (Key.Left, 0),   // around both ends too
        })
        {
            StaTestThread.Invoke(() =>
            {
                Assert.True(UiInput.Press((UIElement)w.FindName(buttons[at])!, key, source));
                Assert.Equal([next], Enumerable.Range(0, 3).Where(i => ((UIElement)w.FindName(panels[i])!).Visibility == Visibility.Visible));
                // Tab comes back to the tab that is open, not to the first one.
                Assert.Equal([next], Enumerable.Range(0, 3).Where(i => ((Control)w.FindName(buttons[i])!).IsTabStop));
            });
            Assert.Equal([tabs[next]], ((SelectionPattern)strip.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection());
            Assert.Equal([next], Enumerable.Range(0, 3).Where(i => Choice(tabs[i]).Current.IsSelected));
            at = next;
        }
        StaTestThread.Invoke(source.Dispose);
    }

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

    [Theory]
    [InlineData("click")]
    [InlineData("arrows")]
    public void A_theme_left_and_chosen_again_has_the_adjustments_it_was_left_with(string how) =>
        StaTestThread.Invoke(() =>
    {
        // 0.3 is under the slider's floor: the dialog shows 45% but must hand back 0.3.
        var w = new SettingsWindow(isBrowserReady: true, themeId: "sharp-dark", cornerStyle: "round",
            fadeDelayPreset: "long", stripAutoHideOverride: false,
            activeOpacityOverride: 0.3, idleOpacityOverride: null);
        var glass = ThemeCatalog.PresetFor("soft-glass");
        var seen = new List<string>();
        var levels = new List<(double, double)>();
        w.ThemePreviewChanged += () => seen.Add(
            $"{w.ThemeId} {w.CornerStyle} {w.FadeDelayPreset} {w.StripAutoHide} {w.EffectiveActiveOpacity}");
        w.OpacityPreviewChanged += (active, idle) => levels.Add((active, idle));

        Choose(w, how, "sharp-dark", "soft-glass");
        Choose(w, how, "soft-glass", "sharp-dark");

        Assert.Equal($"sharp-dark round long False {0.3}", seen[^1]);
        Assert.Equal((0.3, w.IdleWindowOpacity), levels[^1]);
        Assert.Equal("round", w.CornerStyle);
        Assert.Equal("long", w.FadeDelayPreset);
        Assert.False(w.StripAutoHideOverride!.Value);
        Assert.Equal(0.3, w.ActiveOpacityOverride);
        Assert.Null(w.IdleOpacityOverride);
        Assert.True(((RadioButton)w.FindName("CornerStyleRoundChip")!).IsChecked);
        Assert.True(((RadioButton)w.FindName("FadeDelayLongPreset")!).IsChecked);
        Assert.False(((ToggleButton)w.FindName("StripAutoHideToggle")!).IsChecked);
        Assert.Equal(45, ((Slider)w.FindName("ActiveOpacitySlider")!).Value);

        // The other theme keeps its own.
        Choose(w, how, "sharp-dark", "soft-glass");
        Assert.Equal(glass.DefaultFadeDelayPreset, w.FadeDelayPreset);
        Assert.Null(w.ActiveOpacityOverride);
        ((RadioButton)w.FindName("CornerStyleSquareChip")!).IsChecked = true;
        ((Slider)w.FindName("IdleOpacitySlider")!).Value = 60;
        Choose(w, how, "soft-glass", "sharp-dark");
        Assert.Equal("round", w.CornerStyle);
        Assert.Null(w.IdleOpacityOverride);
        Choose(w, how, "sharp-dark", "soft-glass");
        Assert.Equal("square", w.CornerStyle);
        Assert.Equal(0.6, w.IdleOpacityOverride);
        Assert.Null(w.ActiveOpacityOverride);
    });

    [Fact]
    public void Reset_to_theme_defaults_forgets_only_the_current_themes_adjustments() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "sharp-dark", cornerStyle: "round");
        Choose(w, "click", "sharp-dark", "minimal");
        ((RadioButton)w.FindName("CornerStyleSquareChip")!).IsChecked = true;

        ((Button)w.FindName("ResetPresetDefaultsButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Choose(w, "click", "minimal", "sharp-dark");
        Assert.Equal("round", w.CornerStyle);
        Choose(w, "click", "sharp-dark", "minimal");
        Assert.Equal(ThemeCatalog.DefaultCornerStyle, w.CornerStyle);
    });

    [Theory]
    [InlineData(Key.Left, "ThemeSharpDarkPreset")]
    [InlineData(Key.Up, "ThemeSharpDarkPreset")]
    [InlineData(Key.Right, "ThemeSoftGlassPreset")]
    [InlineData(Key.Down, "ThemeSoftGlassPreset")]
    public void An_arrow_key_chooses_the_neighbouring_choice(Key key, string expected) => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, themeId: "minimal");
        var content = (FrameworkElement)w.Content;
        w.Content = null;
        // A real source, never shown.
        using var source = new HwndSource(new HwndSourceParameters("keys")
        {
            WindowStyle = unchecked((int)0x80000000),   // popup, not visible
            PositionX = -30000,
            PositionY = -30000,
            Width = 540,
            Height = 720,
        }) { RootVisual = content };
        content.UpdateLayout();

        var press = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        ((RadioButton)w.FindName("ThemeMinimalPreset")!).RaiseEvent(press);

        Assert.True(press.Handled);
        Assert.True(((RadioButton)w.FindName(expected)!).IsChecked);
    });

    // One case per theme: the dialog's own pictures, read where they are painted.
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_view_pictures_keep_their_bar_and_plate_visible_and_inside_the_corners(string themeId) =>
        StaTestThread.Invoke(() =>
    {
        foreach (var focused in new[] { false, true })
        {
            var w = new SettingsWindow(isBrowserReady: true, themeId: themeId, focusedPresentation: focused);
            w.SelectSettingsTab("stage");
            var content = Lay(w, themeId);
            var pixels = Render(content, 540, 720);
            Color At(string picture, double x, double y)
            {
                var element = (FrameworkElement)w.FindName(picture)!;
                var point = element.TranslatePoint(new Point(x < 0 ? element.ActualWidth + x : x, y), content);
                return pixels((int)point.X, (int)point.Y);
            }
            void AssertApart(Color a, Color b) =>
                Assert.True(ThemeColors.ContrastRatio(a, b) >= 1.25, $"{themeId} focused={focused}: {a} on {b}");

            var bar = At("StandardPicture", 60, 4);
            AssertApart(bar, At("StandardPicture", 60, 12));   // the page under it
            AssertApart(bar, At("StandardPicture", 60, -3));   // the card above it
            var radius = ThemeCatalog.PresetFor(themeId).Radii.Panel;
            // In a rounded corner the card shows, not the bar's square end.
            if (radius > 4)
            {
                Assert.Equal(At("StandardPicture", 60, -3), At("StandardPicture", 0.5, 0.5));
                Assert.Equal(At("StandardPicture", 60, -3), At("StandardPicture", -1.5, 0.5));
            }

            AssertApart(At("FocusedPicture", -40, 12), At("FocusedPicture", 100, 40));   // plate on video
        }
    });

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void A_selected_card_and_a_focused_card_each_look_their_own(string themeId) => StaTestThread.Invoke(() =>
        AssertStatesLookDifferent("PictureCard", themeId, bitmap => bitmap));

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void A_selected_tab_is_underlined_and_focus_looks_different(string themeId) => StaTestThread.Invoke(() =>
    {
        AssertStatesLookDifferent("SettingsTab", themeId, bitmap => bitmap);
        // The words also change weight and color, so the underline needs its own check.
        AssertStatesLookDifferent("SettingsTab", themeId, bitmap => bitmap[^(120 * 4)..], selectionOnly: true);
    });

    private static void AssertStatesLookDifferent(
        string style, string themeId, Func<byte[], byte[]> part, bool selectionOnly = false)
    {
        var dialog = new SettingsWindow(isBrowserReady: true);
        string Look(bool selected, bool focused)
        {
            var choice = new RadioButton
            {
                Style = (Style)dialog.FindResource(style), Content = "Popout", Width = 120, Height = 36,
                IsChecked = selected,
            };
            var host = new Border { Child = choice };
            host.SetResourceReference(Border.BackgroundProperty, "SurfaceBase");
            ThemeResourceApplier.Apply(host.Resources, new ThemeSettings { ThemeId = themeId });
            host.Measure(new Size(120, 36));
            host.Arrange(new Rect(0, 0, 120, 36));
            if (focused)
                choice.SetValue((DependencyPropertyKey)typeof(UIElement)
                    .GetField("IsKeyboardFocusedPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!
                    .GetValue(null)!, true);
            host.UpdateLayout();
            var bitmap = new RenderTargetBitmap(120, 36, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            var bytes = new byte[120 * 36 * 4];
            bitmap.CopyPixels(bytes, 120 * 4, 0);
            return Convert.ToBase64String(part(bytes));
        }

        var plain = Look(false, false);
        var selected = Look(true, false);
        Assert.NotEqual(plain, selected);
        if (selectionOnly) return;
        var focus = Look(false, true);
        Assert.NotEqual(plain, focus);
        Assert.NotEqual(selected, focus);
        Assert.NotEqual(selected, Look(true, true));
    }

    private static FrameworkElement Lay(SettingsWindow w, string themeId)
    {
        var content = (FrameworkElement)w.Content;
        w.Content = null;
        var host = new Border { Child = content };
        ThemeResourceApplier.Apply(host.Resources, new ThemeSettings { ThemeId = themeId });
        host.Measure(new Size(540, 720));
        host.Arrange(new Rect(0, 0, 540, 720));
        host.UpdateLayout();
        return host;
    }

    private static Func<int, int, Color> Render(FrameworkElement content, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        return (x, y) =>
        {
            var bgra = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), bgra, 4, 0);
            return Color.FromRgb(bgra[2], bgra[1], bgra[0]);
        };
    }

    [Fact]
    public void The_footer_is_reached_in_the_order_it_reads() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        var names = new[] { "ResetPresetDefaultsButton", "DoneButton", "CancelButton" };
        var content = Lay(w, "sharp-dark");
        var buttons = names.Select(name => (Button)w.FindName(name)!).ToList();

        // Tab follows the tree; the eye follows the positions.
        var inTreeOrder = Descendants(content).OfType<Button>().Where(buttons.Contains).ToList();
        Assert.Equal(buttons, inTreeOrder);
        var places = buttons.Select(b => b.TranslatePoint(new Point(0, 0), content).X).ToList();
        Assert.Equal(places.Order(), places);
        Assert.All(buttons, b => Assert.Equal(int.MaxValue, KeyboardNavigation.GetTabIndex(b)));
    });

    // A keyed theme: the card a user would pick, by click or by arrow key from where they are.
    private static void Choose(SettingsWindow w, string how, string from, string to)
    {
        if (how == "click")
        {
            Card(w, to).IsChecked = true;
            return;
        }

        DependencyObject row = Card(w, from);
        while (!ChoiceRow.GetIsActive(row)) row = LogicalTreeHelper.GetParent(row);
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(540, 720));
        content.Arrange(new Rect(0, 0, 540, 720));
        content.UpdateLayout();
        var order = new[] { "sharp-dark", "minimal", "soft-glass" };
        var step = Math.Sign(Array.IndexOf(order, to) - Array.IndexOf(order, from));
        for (var at = Card(w, from); at != Card(w, to);)
        {
            at = ChoiceRow.Next(row, at, step)!;
            at.IsChecked = true;   // what the arrow key does, pinned by the key test below
        }
    }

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
