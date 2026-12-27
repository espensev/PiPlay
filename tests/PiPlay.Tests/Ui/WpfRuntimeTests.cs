using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

/// <summary>
/// Layer 3 — live WPF on a shared STA thread. Constructs the real windows (never shown, so
/// WebView2/network are untouched) to prove every {StaticResource} resolves at runtime and the
/// burned-in DependencyProperty values hold, plus a RenderTargetBitmap check that the URL text
/// is not clipped to a band at 150% DPI (the affirmative guard for the "rounding = 0" bug).
/// </summary>
[Trait(TestCategories.Key, TestCategories.Wpf)]
public class WpfRuntimeTests : IDisposable
{
    static WpfRuntimeTests() =>
        // Production records no border-suppression entries at all (that record exists only so these
        // tests can observe intent), so the border lane has to arm it explicitly.
        WindowOpacityApplier.EnableBorderSuppressionTrackingForTests();

    private static PlayerWindow NewPlayer() =>
        // environment is only used in InitializePlayerAsync (Loaded), never in the ctor.
        new(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540);

    // --- Theme resource application: replace the accent entries; DynamicResource
    // consumers re-resolve, including controls already realized in open windows. ---

    [Fact]
    public void ThemeResourceApplier_identical_accent_apply_preserves_all_pair_identities() =>
        StaTestThread.Invoke(() =>
        {
            var resources = new ResourceDictionary();
            var preset = ThemeCatalog.PresetFor("sharp-dark");
            ThemeResourceApplier.ApplyAccentOnly(resources, "#38D996", preset, accentIntensity: 35);
            string[] keys =
            [
                "AccentPrimary", "AccentHover", "AccentPressed", "AccentBorder", "AccentSubtle", "AccentShellTint",
                "AccentChromeGlyph", "OnAccent", "OnAccentHover", "OnAccentPressed", "AccentText",
            ];
            var before = keys
                .SelectMany(key => new[] { key, key + "Color" })
                .ToDictionary(key => key, key => resources[key]);

            ThemeResourceApplier.ApplyAccentOnly(resources, "#38D996", preset, accentIntensity: 35);

            foreach (var (key, value) in before)
                Assert.Same(value, resources[key]);
        });

    [Fact]
    public void ThemeResourceApplier_intensity_only_apply_replaces_only_changed_pairs() =>
        StaTestThread.Invoke(() =>
        {
            var resources = new ResourceDictionary();
            var preset = ThemeCatalog.PresetFor("sharp-dark");
            static Dictionary<string, Color> Expected(DerivedAccentSet set) => new()
            {
                ["AccentPrimary"] = set.Primary,
                ["AccentHover"] = set.Hover,
                ["AccentPressed"] = set.Pressed,
                ["AccentBorder"] = set.Border,
                ["AccentSubtle"] = set.Subtle,
                ["AccentShellTint"] = set.ShellTint,
                ["AccentChromeGlyph"] = set.ChromeGlyph,
                ["OnAccent"] = set.OnAccent,
                ["OnAccentPressed"] = set.OnAccentPressed,
            };

            void AssertTransition(int fromIntensity, int toIntensity)
            {
                ThemeResourceApplier.ApplyAccentOnly(
                    resources, "#38D996", preset, accentIntensity: fromIntensity);
                var before = Expected(ThemeColors.DeriveAccentSet("#38D996", preset, fromIntensity));
                var brushes = before.Keys.ToDictionary(
                    key => key,
                    key => Assert.IsType<SolidColorBrush>(resources[key]));
                var after = Expected(ThemeColors.DeriveAccentSet("#38D996", preset, toIntensity));

                ThemeResourceApplier.ApplyAccentOnly(
                    resources, "#38D996", preset, accentIntensity: toIntensity);

                foreach (var (key, expectedColor) in after)
                {
                    var brush = Assert.IsType<SolidColorBrush>(resources[key]);
                    if (before[key] == expectedColor)
                        Assert.Same(brushes[key], brush);
                    else
                        Assert.NotSame(brushes[key], brush);
                    Assert.Equal(expectedColor, brush.Color);
                    Assert.True(brush.IsFrozen, $"{key} was not frozen.");
                    Assert.Equal(expectedColor, Assert.IsType<Color>(resources[key + "Color"]));
                }
            }

            AssertTransition(fromIntensity: 25, toIntensity: 35);
            AssertTransition(fromIntensity: 75, toIntensity: 90);
        });

    [Fact]
    public void ThemeResourceApplier_repairs_missing_or_wrong_typed_accent_entries() =>
        StaTestThread.Invoke(() =>
        {
            var resources = new ResourceDictionary
            {
                ["AccentPrimary"] = "not a brush",
                ["AccentPrimaryColor"] = "not a color",
            };
            var preset = ThemeCatalog.PresetFor("sharp-dark");
            var expected = ThemeColors.DeriveAccentSet("#38D996", preset, 35).Primary;

            ThemeResourceApplier.ApplyAccentOnly(resources, "#38D996", preset, accentIntensity: 35);

            var brush = Assert.IsType<SolidColorBrush>(resources["AccentPrimary"]);
            Assert.Equal(expected, brush.Color);
            Assert.True(brush.IsFrozen);
            Assert.Equal(expected, Assert.IsType<Color>(resources["AccentPrimaryColor"]));
        });

    [Fact]
    public void ThemeResourceApplier_applies_palette_and_radii_from_the_preset() => StaTestThread.Invoke(() =>
    {
        var res = new ResourceDictionary();
        ThemeResourceApplier.Apply(res, new ThemeSettings { ThemeId = "soft-glass" });

        // Every palette brush key lands as a frozen brush matching the preset palette, with its
        // companion Color token in step.
        var palette = ThemeCatalog.PresetFor("soft-glass").Palette;
        string[] hexes =
        [
            palette.AppBackground, palette.SurfaceBase, palette.SurfaceRaised, palette.SurfaceHover,
            palette.BorderSubtle, palette.BorderStrong, palette.TextPrimary, palette.TextSecondary,
            palette.Danger,
        ];
        for (var i = 0; i < ThemeResourceApplier.PaletteBrushKeys.Length; i++)
        {
            var key = ThemeResourceApplier.PaletteBrushKeys[i];
            var brush = Assert.IsType<SolidColorBrush>(res[key]);
            Assert.True(brush.IsFrozen, $"{key} brush not frozen.");
            Assert.Equal(ThemeColors.ParseColor(hexes[i]), brush.Color);
            Assert.Equal(brush.Color, (Color)res[key + "Color"]);
        }

        // The destructive label is picked for the preset's Danger fill (review 2026-11-29 M-10):
        // white on the shipped reds is only ~3.5:1, so the applier derives an AA-readable OnDanger.
        var onDanger = Assert.IsType<SolidColorBrush>(res["OnDanger"]);
        var expectedDangerLabel = ThemeColors.EnsureReadableForeground(ThemeColors.ParseColor(palette.Danger));
        Assert.Equal(expectedDangerLabel, onDanger.Color);
        Assert.Equal(expectedDangerLabel, (Color)res["OnDangerColor"]);
        Assert.True(ThemeColors.ContrastRatio(expectedDangerLabel, ThemeColors.ParseColor(palette.Danger)) >= 4.5);

        // Radius tokens follow the preset's ThemeRadii. Expected values derive from the catalog so
        // this apply-mechanism test never re-pins literal radii when the preset profile changes.
        var radii = ThemeCatalog.PresetFor("soft-glass").Radii;
        Assert.Equal(new CornerRadius(radii.Button), res["RadiusButton"]);

        // The corner-style override swaps radii but never the palette.
        var overridden = new ResourceDictionary();
        ThemeResourceApplier.Apply(overridden,
            new ThemeSettings { ThemeId = "soft-glass", CornerStyle = "square" });
        Assert.Equal(new CornerRadius(0), overridden["RadiusButton"]);
        Assert.Equal(ThemeColors.ParseColor(palette.AppBackground),
            ((SolidColorBrush)overridden["AppBackground"]).Color);

        // An unknown theme id falls back to sharp-dark values end to end.
        var fallback = new ResourceDictionary();
        ThemeResourceApplier.Apply(fallback, new ThemeSettings { ThemeId = "no-such-theme" });
        Assert.Equal(ThemeColors.ParseColor(ThemeCatalog.PresetFor("sharp-dark").Palette.AppBackground),
            ((SolidColorBrush)fallback["AppBackground"]).Color);
        Assert.Equal(new CornerRadius(ThemeCatalog.PresetFor("sharp-dark").Radii.Button), fallback["RadiusButton"]);
    });

    [Fact]
    public void ThemeResourceApplier_derives_and_applies_the_accent_state_tokens() => StaTestThread.Invoke(() =>
    {
        // Phase B / Task 4: the applier derives the accent state set for the resolved (accent x theme)
        // and replaces every token + its Color companion, so DynamicResource consumers re-resolve.
        // Uses dim steel on soft-glass — the CON-1 case whose pressed foreground must flip to white.
        var res = new ResourceDictionary();
        ThemeResourceApplier.Apply(res, new ThemeSettings { ThemeId = "soft-glass", AccentColor = "#4A8FAB" });

        var expected = ThemeColors.DeriveAccentSet("#4A8FAB", ThemeCatalog.PresetFor("soft-glass"));
        void AssertToken(string key, Color color)
        {
            var brush = Assert.IsType<SolidColorBrush>(res[key]);
            Assert.True(brush.IsFrozen, $"{key} brush not frozen.");
            Assert.Equal(color, brush.Color);
            Assert.Equal(color, (Color)res[key + "Color"]);   // companion Color in step
        }
        AssertToken("AccentPrimary", expected.Primary);
        AssertToken("OnAccent", expected.OnAccent);
        AssertToken("AccentHover", expected.Hover);
        AssertToken("AccentPressed", expected.Pressed);
        AssertToken("OnAccentPressed", expected.OnAccentPressed);
        AssertToken("AccentBorder", expected.Border);
        AssertToken("AccentSubtle", expected.Subtle);
        AssertToken("AccentShellTint", expected.ShellTint);
        AssertToken("AccentChromeGlyph", expected.ChromeGlyph);
        AssertToken("OnAccentHover", expected.OnAccentHover);
        AssertToken("AccentText", expected.AccentText);

        // The hovered label is picked for the hover fill (review 2026-11-29 M-10), not reused
        // from the resting button; both must clear WCAG AA on their own fills.
        Assert.True(ThemeColors.ContrastRatio(expected.OnAccentHover, expected.Hover) >= 4.5);
        Assert.True(ThemeColors.ContrastRatio(expected.AccentText, expected.ShellTint) >= 4.5);

        // CON-1 remains a contrast contract even when the presentation fill itself is lifted.
        Assert.True(ThemeColors.ContrastRatio(expected.OnAccentPressed, expected.Pressed) >= 4.5);
    });

    [Fact]
    public void ThemeResourceApplier_applies_density_and_border_tokens_from_the_preset() => StaTestThread.Invoke(() =>
    {
        // Task 5: the applier replaces the density doubles + padding/border Thicknesses from the
        // preset's ThemeDensity, so DynamicResource consumers re-resolve. Soft Glass is the airy end.
        var res = new ResourceDictionary();
        ThemeResourceApplier.Apply(res, new ThemeSettings { ThemeId = "soft-glass" });

        var density = ThemeCatalog.PresetFor("soft-glass").Density;
        Assert.Equal(density.ControlHeight, (double)res["DensityControlHeight"]);
        Assert.Equal(density.IconButtonSize, (double)res["DensityIconButtonSize"]);
        Assert.Equal(density.ScrollbarThickness, (double)res["DensityScrollbarThickness"]);
        Assert.Equal(density.ButtonPadding, (Thickness)res["DensityButtonPadding"]);
        Assert.Equal(density.InputPadding, (Thickness)res["DensityInputPadding"]);
        Assert.Equal(density.ToolTipPadding, (Thickness)res["DensityToolTipPadding"]);
        // BorderThicknessDefault resolves as a Thickness struct (a double/string would crash the
        // .NET 10 DynamicResource BorderThickness consumer).
        Assert.Equal(density.BorderThicknessDefault, (Thickness)res["BorderThicknessDefault"]);

        // An unknown theme id falls back to sharp-dark density end to end (the compact profile).
        var fallback = new ResourceDictionary();
        ThemeResourceApplier.Apply(fallback, new ThemeSettings { ThemeId = "no-such-theme" });
        Assert.Equal(ThemeCatalog.PresetFor("sharp-dark").Density.ControlHeight, (double)fallback["DensityControlHeight"]);
        Assert.Equal(ThemeCatalog.PresetFor("sharp-dark").Density.ButtonPadding, (Thickness)fallback["DensityButtonPadding"]);
    });

    [Fact]
    public void ThemeResourceApplier_sets_inner_elevation_effects_and_clears_them_for_sharp() => StaTestThread.Invoke(() =>
    {
        // Soft Glass gets frozen DropShadowEffects whose blur/depth/opacity match the preset's
        // ThemeElevation (ElevationPopup feeds popups; ElevationPanel raised inner panels).
        var res = new ResourceDictionary();
        ThemeResourceApplier.Apply(res, new ThemeSettings { ThemeId = "soft-glass" });

        var elevation = ThemeCatalog.PresetFor("soft-glass").Elevation!;
        var popup = Assert.IsType<DropShadowEffect>(res["ElevationPopup"]);
        Assert.True(popup.IsFrozen, "ElevationPopup effect must be frozen (shareable across windows).");
        Assert.Equal(elevation.PopupBlurRadius, popup.BlurRadius);
        Assert.Equal(elevation.PopupShadowDepth, popup.ShadowDepth);
        Assert.Equal(elevation.PopupOpacity, popup.Opacity);
        var panel = Assert.IsType<DropShadowEffect>(res["ElevationPanel"]);
        Assert.True(panel.IsFrozen);
        Assert.Equal(elevation.PanelBlurRadius, panel.BlurRadius);
        Assert.Equal(elevation.PanelShadowDepth, panel.ShadowDepth);
        Assert.Equal(elevation.PanelOpacity, panel.Opacity);

        // Switching to Sharp Dark CLEARS the inner shadow: the applier overwrites the prior effect with
        // a literal null (Sharp is flat; a no-op DropShadowEffect would still cost per-frame raster).
        // Re-applying onto the same dict proves the null write actively lands — stronger than a
        // Contains() check on an empty dictionary, and it mirrors a real soft-glass -> sharp switch.
        ThemeResourceApplier.Apply(res, new ThemeSettings { ThemeId = "sharp-dark" });
        Assert.Null(res["ElevationPopup"]);
        Assert.Null(res["ElevationPanel"]);
    });

    [Fact]
    public void Theme_restyle_reaches_dynamic_surface_and_radius_consumers() => StaTestThread.Invoke(() =>
    {
        // The PR #18 replace-not-mutate mechanism, applied verbatim to the new tokens: a DarkButton
        // resolves {DynamicResource SurfaceRaised} (fill) and {DynamicResource RadiusButton}
        // (template corner), so REPLACING those app entries restyles consumers at realize time.
        var originalSurface = Application.Current.Resources["SurfaceRaised"];
        var originalRadius = Application.Current.Resources["RadiusButton"];
        try
        {
            var sentinel = Color.FromRgb(0x12, 0x34, 0x56);
            var brush = new SolidColorBrush(sentinel);
            brush.Freeze();
            Application.Current.Resources["SurfaceRaised"] = brush;
            Application.Current.Resources["RadiusButton"] = new CornerRadius(13);

            var btn = new Button { Style = (Style)Application.Current.FindResource("DarkButton") };
            btn.Measure(new Size(200, 40));   // realize: style + template resolve the replaced entries
            Assert.Equal(sentinel, ((SolidColorBrush)btn.Background).Color);
            var bd = (Border)btn.Template.FindName("bd", btn);
            Assert.Equal(new CornerRadius(13), bd.CornerRadius);
        }
        finally
        {
            Application.Current.Resources["SurfaceRaised"] = originalSurface;   // never pollute the shared app
            Application.Current.Resources["RadiusButton"] = originalRadius;
        }
    });

    [Fact]
    public void Theme_restyle_reaches_dynamic_density_consumers() => StaTestThread.Invoke(() =>
    {
        // TG-8: realized button/input styles re-resolve the new density/border tokens via
        // DynamicResource — the same replace-not-mutate mechanism proven for surface/radius above, now
        // for Padding/BorderThickness/MinHeight. Replacing the app entries restyles realized consumers.
        var originalPad = Application.Current.Resources["DensityButtonPadding"];
        var originalBorder = Application.Current.Resources["BorderThicknessDefault"];
        var originalHeight = Application.Current.Resources["DensityControlHeight"];
        try
        {
            Application.Current.Resources["DensityButtonPadding"] = new Thickness(7, 3, 7, 3);
            Application.Current.Resources["BorderThicknessDefault"] = new Thickness(4);
            Application.Current.Resources["DensityControlHeight"] = 41.0;

            var btn = new Button { Style = (Style)Application.Current.FindResource("DarkButton") };
            btn.Measure(new Size(200, 60));   // realize: style setters resolve the replaced entries
            Assert.Equal(new Thickness(7, 3, 7, 3), btn.Padding);
            Assert.Equal(new Thickness(4), btn.BorderThickness);

            var accent = new Button { Style = (Style)Application.Current.FindResource("AccentButton") };
            accent.Measure(new Size(200, 60));
            Assert.Equal(new Thickness(4), accent.BorderThickness);

            var box = new TextBox { Style = (Style)Application.Current.FindResource("DarkTextBox") };
            box.Measure(new Size(200, 60));
            Assert.Equal(41.0, box.MinHeight);
        }
        finally
        {
            Application.Current.Resources["DensityButtonPadding"] = originalPad;   // never pollute the shared app
            Application.Current.Resources["BorderThicknessDefault"] = originalBorder;
            Application.Current.Resources["DensityControlHeight"] = originalHeight;
        }
    });

    [Fact]
    public void Accent_recolor_fills_accent_button() => StaTestThread.Invoke(() =>
    {
        // The AccentButton wears the accent as its fill. REPLACING the App resource changes
        // what the consumer resolves — the recolor mechanism the compiled-BAML frozen seed brushes
        // cannot satisfy by mutation. (Resolution asserted at realize-time for this untethered button.)
        var original = Application.Current.Resources["AccentPrimary"];
        try
        {
            var sentinel = Color.FromRgb(0x12, 0x34, 0x56);
            var brush = new SolidColorBrush(sentinel);
            brush.Freeze();
            Application.Current.Resources["AccentPrimary"] = brush;

            var btn = new Button { Style = (Style)Application.Current.FindResource("AccentButton") };
            btn.Measure(new Size(200, 40));   // realize: Background resolves the replaced resource
            Assert.Equal(sentinel, ((SolidColorBrush)btn.Background).Color);
        }
        finally
        {
            Application.Current.Resources["AccentPrimary"] = original;   // never pollute the shared app
        }
    });

    [Fact]
    public void AccentButton_foreground_resolves_the_on_accent_token() => StaTestThread.Invoke(() =>
    {
        var original = Application.Current.Resources["OnAccent"];
        try
        {
            var sentinel = Color.FromRgb(0xAB, 0xCD, 0xEF);
            var brush = new SolidColorBrush(sentinel);
            brush.Freeze();
            Application.Current.Resources["OnAccent"] = brush;

            var btn = new Button { Style = (Style)Application.Current.FindResource("AccentButton") };
            btn.Measure(new Size(200, 40));   // realize: Foreground resolves the replaced resource
            Assert.Equal(sentinel, ((SolidColorBrush)btn.Foreground).Color);
        }
        finally
        {
            Application.Current.Resources["OnAccent"] = original;   // never pollute the shared app
        }
    });

    [Fact]
    public void PopOutButton_nested_text_uses_pixel_aligned_rendering() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        var label = (TextBlock)w.FindName("PopOutButtonText")!;
        var icon = (TextBlock)w.FindName("PopOutButtonIcon")!;

        foreach (var text in new[] { label, icon })
        {
            Assert.Equal(TextFormattingMode.Display, TextOptions.GetTextFormattingMode(text));
            Assert.Equal(TextHintingMode.Fixed, TextOptions.GetTextHintingMode(text));
            Assert.Equal(TextRenderingMode.Grayscale, TextOptions.GetTextRenderingMode(text));
            Assert.Equal(((Button)w.FindName("PopOutButton")!).Foreground, text.Foreground);
        }
    });

    [Fact]
    public void SettingsWindow_shows_the_tested_privacy_wording() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);
        Assert.Equal(PiPlay.Services.PrivacyService.ResetDescription,
            ((TextBlock)w.FindName("ResetDescriptionText")!).Text);
        Assert.Equal(PiPlay.Services.PrivacyService.ClearDescription,
            ((TextBlock)w.FindName("ClearDescriptionText")!).Text);
        Assert.Equal(PiPlay.Services.PrivacyService.ResetActionLabel,
            (string)((Button)w.FindName("ResetAppStateButton")!).Content);
        Assert.Equal(PiPlay.Services.PrivacyService.ClearActionLabel,
            (string)((Button)w.FindName("ClearBrowserDataButton")!).Content);
    });

    [Fact]
    public void SettingsWindow_explains_when_a_previous_clear_is_still_running() => StaTestThread.Invoke(() =>
    {
        var dialog = new SettingsWindow(
            isBrowserReady: true,
            clearBrowserDataUnavailableHint: PrivacyService.ClearAlreadyRunningHint);
        var clear = (Button)dialog.FindName("ClearBrowserDataButton")!;

        Assert.True(((Button)dialog.FindName("ResetAppStateButton")!).IsEnabled);
        Assert.False(clear.IsEnabled);
        Assert.Equal(PrivacyService.ClearAlreadyRunningHint, clear.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(clear));

        dialog.SetClearBrowserDataAvailability(isBrowserReady: true);
        Assert.True(((Button)dialog.FindName("ResetAppStateButton")!).IsEnabled);
        Assert.True(clear.IsEnabled);
        Assert.Null(clear.ToolTip);

        dialog.SetClearBrowserDataAvailability(isBrowserReady: false);
        Assert.True(((Button)dialog.FindName("ResetAppStateButton")!).IsEnabled);
        Assert.False(clear.IsEnabled);
        Assert.Equal(PrivacyService.ClearNotReadyHint, clear.ToolTip);
    });

    // --- Resolved DependencyProperty invariants (runtime counterpart to Layer 1) ---

    [Fact]
    public void MainWindow_holds_layout_and_airspace_invariants() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        Assert.False(w.UseLayoutRounding);
        Assert.False(w.AllowsTransparency);
        Assert.Equal(WindowStyle.None, w.WindowStyle);
        var chrome = WindowChrome.GetWindowChrome(w);
        Assert.NotNull(chrome);
        Assert.Equal(new CornerRadius(0), chrome!.CornerRadius);
    });

    [Fact]
    public void PlayerWindow_holds_layout_and_airspace_invariants() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Assert.False(w.UseLayoutRounding);
        Assert.False(w.AllowsTransparency);
        Assert.Equal(WindowStyle.None, w.WindowStyle);
        Assert.Equal(new CornerRadius(0), WindowChrome.GetWindowChrome(w)!.CornerRadius);
    });

    [Fact]
    public void Expanded_resize_hook_returns_diagonal_corner_for_real_nchittest_message() => StaTestThread.Invoke(() =>
    {
        var w = new Window
        {
            Width = 240,
            Height = 160,
            Left = 100,
            Top = 100,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            AllowsTransparency = false,
            Opacity = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };

        WindowChrome.SetWindowChrome(w, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(BorderlessResizeHitTestPolicy.ResizeBorderDip),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });
        BorderlessWindowHelper.EnableExpandedResizeZones(w);

        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        w.Show();
        w.UpdateLayout();
        Assert.True(BorderlessWindowHelper.HasExpandedResizeSubclassForTests(hwnd));
        // Probe a point inside the top resize band (y < ResizeBorderDip) and within the configured
        // left corner length — policy-relative so owner tuning needs no recalibration.
        var probeY = BorderlessResizeHitTestPolicy.ResizeBorderDip / 2;
        const double probeX = 20;
        var p = w.PointToScreen(new Point(probeX, probeY));
        var roundTrip = w.PointFromScreen(p);
        Assert.InRange(roundTrip.X, probeX - 0.5, probeX + 0.5);
        Assert.InRange(roundTrip.Y, probeY - 0.5, probeY + 0.5);
        var result = SendMessage(hwnd, WM_NCHITTEST, IntPtr.Zero, MakeLParam((int)p.X, (int)p.Y));

        Assert.Equal(BorderlessResizeHitTestPolicy.HTTOPLEFT, result.ToInt32());
    });

    // --- Popout Expand geometry (Q-7): Expand is the decided full-monitor cover (ToggleExpandedState) ---

    // PlayerWindow cannot be shown here (Loaded starts WebView2), so this is the PlayerWindow.xaml
    // window recipe on a real, shown HWND with the same native helpers PlayerWindow installs.
    private static Window NewPopoutShapedWindow()
    {
        var w = new Window
        {
            Width = 480,
            Height = 270,
            Left = 100,
            Top = 100,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            AllowsTransparency = false,
            Opacity = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        WindowChrome.SetWindowChrome(w, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(BorderlessResizeHitTestPolicy.ResizeBorderDip),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });
        BorderlessWindowHelper.EnableExpandedResizeZones(w);
        BorderlessWindowHelper.EnableFullMonitorMaximize(w);
        return w;
    }

    [Fact]
    public void Popout_shaped_window_expands_to_exactly_its_monitor_without_a_work_area_clip() =>
        StaTestThread.Invoke(() =>
        {
            var w = NewPopoutShapedWindow();
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            w.Show();
            try
            {
                // Name the monitor under test before anything moves: the primary, with the window
                // at the center of its work area. Shown at its launch position the window sat next
                // to the edge the left-hand monitor shares, and in one run of 34 Windows resolved
                // the restore against that monitor: the window came back exactly one monitor width
                // to the left while both coverage checks had passed.
                var monitor = PrimaryMonitor();
                Assert.True(GetWindowRect(hwnd, out var launched));
                SetWindowPos(hwnd, IntPtr.Zero,
                    (monitor.rcWork.Left + monitor.rcWork.Right - (launched.Right - launched.Left)) / 2,
                    (monitor.rcWork.Top + monitor.rcWork.Bottom - (launched.Bottom - launched.Top)) / 2,
                    0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                Assert.True(GetWindowRect(hwnd, out var floating));

                w.WindowState = WindowState.Maximized;
                AssertCoversMonitor(hwnd, monitor.rcMonitor, "after Expand");

                // WindowChrome re-clips to rcWork on any size-changing WM_WINDOWPOSCHANGED while
                // maximized (DPI/monitor/work-area changes), not only on the maximize transition.
                Assert.True(GetWindowRect(hwnd, out var expanded));
                Assert.True(SetWindowPos(hwnd, IntPtr.Zero, expanded.Left, expanded.Top,
                    expanded.Right - expanded.Left, expanded.Bottom - expanded.Top,
                    SWP_NOZORDER | SWP_NOACTIVATE));
                AssertCoversMonitor(hwnd, monitor.rcMonitor, "after a size-changing WM_WINDOWPOSCHANGED");

                w.WindowState = WindowState.Normal;
                Assert.True(GetWindowRect(hwnd, out var restored));
                Assert.True(floating.Equals(restored), $"restored: window={restored} floating={floating} " +
                    $"monitor={monitor.rcMonitor} dip=({w.Left},{w.Top})");

                w.WindowState = WindowState.Maximized;
                AssertCoversMonitor(hwnd, monitor.rcMonitor, "after a second Expand");
            }
            finally
            {
                w.Close();
            }
        });

    [Fact]
    public void Popout_controls_keep_their_upper_edge_in_the_resize_band() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = w.Top = -10000;
        w.ShowActivated = w.ShowInTaskbar = false;
        w.Opacity = 0;
        w.StartBrowserForTests = () => Task.Delay(Timeout.Infinite);
        try
        {
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            w.Show();
            w.UpdateLayout();
            var corner = w.PointToScreen(new Point(w.ActualWidth - 4, 6));
            Assert.Equal(BorderlessResizeHitTestPolicy.HTTOPRIGHT, SendMessage(hwnd, WM_NCHITTEST,
                IntPtr.Zero, MakeLParam((int)corner.X, (int)corner.Y)).ToInt32());
            foreach (var button in new ButtonBase[] { w.CloseButton, w.ExpandButton, w.PinToggle, w.FadeToggle,
                         w.PresentationToggle, w.SettingsButton, w.SaveProfileButton })
            {
                Assert.True(button.IsVisible && button.IsEnabled);
                var screen = button.PointToScreen(new Point(button.ActualWidth / 2, 2));
                Assert.InRange(w.PointFromScreen(screen).Y, 0, BorderlessResizeHitTestPolicy.ResizeBorderDip);
                var hit = SendMessage(hwnd, WM_NCHITTEST, IntPtr.Zero, MakeLParam((int)screen.X, (int)screen.Y));
                Assert.True(hit.ToInt32() == 1, $"{button.Name} got hit code {hit}, expected HTCLIENT");
            }
        }
        finally { w.Close(); }
    });

    [Fact]
    public void PlayerWindow_installs_the_full_monitor_expand_on_its_hwnd() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var hwnd = new WindowInteropHelper(w).EnsureHandle();

        Assert.True(BorderlessWindowHelper.HasFullMonitorMaximizeSubclassForTests(hwnd));
        Assert.True(BorderlessWindowHelper.HasExpandedResizeSubclassForTests(hwnd));
        w.Close();
    });

    // One assertion carrying every measurement, so a red run on a real desktop is itself the evidence.
    private static MONITORINFO PrimaryMonitor()
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        Assert.True(GetMonitorInfo(MonitorFromPoint(0, MONITOR_DEFAULTTOPRIMARY), ref info));
        return info;
    }

    // The monitor is passed in, not read back from the window: the caller names it once, so a
    // maximize that lands on another same-sized monitor is reported here instead of passing.
    private static void AssertCoversMonitor(IntPtr hwnd, Win32Rect monitor, string when)
    {
        Assert.True(GetWindowRect(hwnd, out var window));
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        Assert.True(GetMonitorInfo(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info));
        var region = DescribeWindowRegion(hwnd);
        var measured =
            $"{when}: window={window} monitor={monitor} windowMonitor={info.rcMonitor} work={info.rcWork} " +
            $"region={region} dpi={GetDpiForWindow(hwnd)} style=0x{GetWindowLongPtrW(hwnd, -16).ToInt64():X}";
        Assert.True(window.Equals(monitor) && region == "none", measured);
    }

    private static string DescribeWindowRegion(IntPtr hwnd)
    {
        var probe = CreateRectRgn(0, 0, 0, 0);
        try
        {
            var kind = GetWindowRgn(hwnd, probe);
            if (kind == 0) return "none"; // ERROR: the window has no region
            _ = GetRgnBox(probe, out var box);
            return $"{(kind == 1 ? "empty" : kind == 2 ? "rect" : "complex")} box={box}";
        }
        finally
        {
            _ = DeleteObject(probe);
        }
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private record struct Win32Rect(int Left, int Top, int Right, int Bottom)
    {
        public override string ToString() => $"({Left},{Top})-({Right},{Bottom}) {Right - Left}x{Bottom - Top}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public Win32Rect rcMonitor;
        public Win32Rect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Win32Rect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    // POINT is two ints passed by value: one 64-bit integer.
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(long point, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(IntPtr hwnd, IntPtr region);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern int GetRgnBox(IntPtr region, out Win32Rect box);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [Fact]
    public void MainWindow_dark_accent_uses_safe_primary_for_pin_and_hint() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.ReplaceSettingsForTests(new AppSettings());
        var pin = (ToggleButton)w.FindName("PinToggle")!;
        var hint = (TextBlock)w.FindName("PinnedHint")!;

        // Default settings resolve to the sharp-dark default cyan on both the source Pin glyph and hint.
        var defaultAccent = (SolidColorBrush)ToggleAccent.GetCheckedBrush(pin)!;
        Assert.Equal(ThemeColors.ParseColor(ThemeCatalog.DefaultAccentColor), defaultAccent.Color);
        Assert.Equal(defaultAccent.Color, ((SolidColorBrush)hint.Foreground).Color);

        w.ReplaceSettingsForTests(new AppSettings
        {
            Theme = new ThemeSettings { ThemeId = "sharp-dark", AccentColor = "#131820" },
        });
        var expected = ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color;

        Assert.Equal(expected, ((SolidColorBrush)ToggleAccent.GetCheckedBrush(pin)!).Color);
        // The hint is small accent TEXT: it rides the AA-grade AccentText token (review 2026-11-29
        // M-11), lifted off the dark accent rather than reusing the fill color.
        var expectedText = ThemeColors.DeriveAccentSet(
            "#131820", ThemeCatalog.PresetFor("sharp-dark")).AccentText;
        Assert.Equal(expectedText, ((SolidColorBrush)hint.Foreground).Color);
        Assert.True(ThemeColors.ContrastRatio(
            expected, ThemeColors.ParseColor(ThemeCatalog.PresetFor("sharp-dark").Palette.SurfaceHover)) >= 3.0);
    });

    [Fact]
    public void MainWindow_resolves_popout_preferences_from_theme_overrides() => StaTestThread.Invoke(() =>
    {
        // Regression for PR #18 review: the ThemePreferenceResolver tests were correct, but
        // MainWindow still fed new/reapplied popouts from the stale legacy PlayerSettings fields.
        var w = new MainWindow();
        w.ReplaceSettingsForTests(new AppSettings
        {
            Player = new PlayerSettings(),
            Theme = new ThemeSettings
            {
                AccentColor = "#A78BFA",
                FadeDelayPreset = "short",
                ActiveWindowOpacity = 0.6,
                IdleWindowOpacity = 0.4,
                StripAutoHide = false,
                CornerStyle = "round",
            },
        });

        var prefs = w.EffectivePlayerPreferencesForTests;

        Assert.Equal("#A78BFA", prefs.AccentColor);
        Assert.Equal(700, prefs.FadeDelayMs);
        Assert.Equal(0.6, prefs.ActiveWindowOpacity);
        Assert.Equal(0.4, prefs.IdleWindowOpacity);
        Assert.False(prefs.StripAutoHide);
        Assert.Equal("round", prefs.CornerStyle);
    });

    [Fact]
    public void PlayerWindow_applies_one_accent_to_pin_and_fade_and_the_delay() => StaTestThread.Invoke(() =>
    {
        var w = new PlayerWindow(
            environment: null!,
            url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false,
            placement: null,
            defaultWidth: 960,
            defaultHeight: 540,
            accentColor: "#38D996",
            fadeDelayMs: 2200);

        var pin = (ToggleButton)w.FindName("PinToggle")!;
        var fade = (ToggleButton)w.FindName("FadeToggle")!;

        // One accent brush drives BOTH toggles: the same frozen instance, colored
        // from Theme.AccentColor.
        Assert.Same(ToggleAccent.GetCheckedBrush(pin), ToggleAccent.GetCheckedBrush(fade));
        Assert.Equal(Color.FromRgb(0x38, 0xD9, 0x96), ((SolidColorBrush)ToggleAccent.GetCheckedBrush(pin)!).Color);

        w.ApplyAppearance("#A78BFA", 700);
        Assert.Equal(Color.FromRgb(0xA7, 0x8B, 0xFA), ((SolidColorBrush)ToggleAccent.GetCheckedBrush(pin)!).Color);
        Assert.Equal(Color.FromRgb(0xA7, 0x8B, 0xFA), ((SolidColorBrush)ToggleAccent.GetCheckedBrush(fade)!).Color);
        Assert.Equal(TimeSpan.FromMilliseconds(700), w.FadeIdleDelayForTests);

        w.ApplyAppearance("#131820", 700);
        var surface = ((SolidColorBrush)Application.Current.Resources["SurfaceHover"]).Color;
        var darkDisplay = ((SolidColorBrush)ToggleAccent.GetCheckedBrush(pin)!).Color;
        Assert.True(ThemeColors.ContrastRatio(darkDisplay, surface) >= 3.0);
        Assert.Equal(darkDisplay, ((SolidColorBrush)ToggleAccent.GetCheckedBrush(fade)!).Color);
    });

    [Fact]
    public void MainWindow_active_opacity_reaches_only_the_source_title_bar_background() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.ReplaceSettingsForTests(new AppSettings
        {
            Theme = new ThemeSettings { ActiveWindowOpacity = 0.63 },
        });

        var backdrop = (Border)w.FindName("MainBarBackdrop")!;
        var title = (TextBlock)w.FindName("TitleText")!;
        Assert.Equal(0.63, backdrop.Opacity);
        Assert.Equal(1.0, title.Opacity);   // text/buttons do not inherit the background fade
        Assert.Equal(1.0, w.Opacity);       // browser/window stay opaque
    });

    [Fact]
    public void MainWindow_full_theme_preview_and_cancel_restore_palette_and_bar_opacity() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.ReplaceSettingsForTests(new AppSettings
        {
            Theme = new ThemeSettings { ThemeId = "sharp-dark" },
        });
        var preview = new SettingsWindow(isBrowserReady: true, themeId: "soft-glass");

        w.PreviewThemeForTests(preview);
        Assert.Equal(ThemeColors.ParseColor("#070C14"),
            ((SolidColorBrush)Application.Current.Resources["AppBackground"]).Color);
        Assert.Equal(0.82, ((Border)w.FindName("MainBarBackdrop")!).Opacity);

        w.RevertAppearancePreviewForTests();
        Assert.Equal(ThemeColors.ParseColor("#050609"),
            ((SolidColorBrush)Application.Current.Resources["AppBackground"]).Color);
        Assert.Equal(1.0, ((Border)w.FindName("MainBarBackdrop")!).Opacity);
    });

    /// <summary>
    /// Cancelling Settings must undo the WHOLE preview transaction, and a palette check alone does not
    /// prove that: RevertAppearancePreview's ApplyThemeResources repaints the accent from the GLOBAL
    /// Theme.AccentColor, so with a colored profile active it is the FOLLOWING ApplyResolvedAccent that
    /// puts the profile's color back. Drop that one line and dismissing Settings leaves the app wearing
    /// the wrong color — a mutation the palette-only guard could not see. The open popout is the other
    /// half: nothing else can show that the player was left on the previewed appearance.
    /// </summary>
    [Fact]
    public void MainWindow_cancel_restores_the_profile_accent_and_the_open_player() => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings
        {
            ActiveProfileName = "Violet",
            Theme = new ThemeSettings
            {
                ThemeId = "sharp-dark",
                AccentColor = "#00D4FF",       // the GLOBAL accent: what a half-done revert would paint
                AccentIntensity = 50,
                // Deliberately NOT the dialog's default ("normal" = 1200ms): a persisted value the
                // preview cannot coincidentally restore, so the fade assertion below discriminates.
                FadeDelayPreset = "long",      // 2200ms
            },
            Profiles =
            {
                new Profile
                {
                    Name = "Violet",
                    Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                    AccentColor = "#A78BFA",   // the accent actually on screen
                },
            },
        };

        var w = new MainWindow();
        w.ReplaceSettingsForTests(settings);
        w.SelectProfileForTests("Violet");

        var player = new PlayerWindow(
            environment: null!,
            url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false,
            placement: null,
            defaultWidth: 960,
            defaultHeight: 540,
            accentColor: "#A78BFA",
            fadeDelayMs: 2200);
        w.AttachPlayerForTests(player);

        // Preview a different preset AND a different reach, exactly as dragging in Settings would.
        var preview = new SettingsWindow(isBrowserReady: true, themeId: "soft-glass", accentIntensity: 100);
        w.PreviewThemeForTests(preview);

        // The preview really did reach the open popout — otherwise the revert below proves nothing.
        Assert.Equal((0.82, 0.72), player.WindowOpacityLevelsForTests);
        Assert.Equal(TimeSpan.FromMilliseconds(1200), player.FadeIdleDelayForTests);

        w.RevertAppearancePreviewForTests();

        // The accent must return to the PROFILE's color at the PERSISTED reach — not the global accent,
        // and not the previewed reach.
        var expected = ThemeColors.DeriveAccentSet("#A78BFA", ThemeCatalog.PresetFor("sharp-dark"), 50);
        Assert.Equal(expected.Primary, ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color);
        Assert.Equal(expected.ChromeGlyph, ((SolidColorBrush)Application.Current.Resources["AccentChromeGlyph"]).Color);
        Assert.Equal("#A78BFA", w.ResolvedAccentColorForTests);
        Assert.Equal(50, w.EffectiveAccentIntensityForTests);

        // ...and the open popout must be back on the persisted appearance, not the previewed one.
        Assert.Equal((1.0, 1.0), player.WindowOpacityLevelsForTests);
        Assert.Equal(TimeSpan.FromMilliseconds(2200), player.FadeIdleDelayForTests);

        w.AttachPlayerForTests(null);
        player.Close();
    });

    [Fact]
    public void Existing_settings_dialog_is_raised_above_a_pinned_repeat_requester() => StaTestThread.Invoke(() =>
    {
        var source = new MainWindow();
        var dialog = new SettingsWindow(isBrowserReady: true);
        var pinnedRequester = new Window { Topmost = true };

        source.PrepareExistingSettingsDialogForTests(dialog, pinnedRequester);

        Assert.True(dialog.Topmost);
    });

    [Fact]
    public void A_message_opens_above_a_pinned_Popout_that_may_cover_its_owner() => StaTestThread.Invoke(() =>
    {
        var popout = new Window
        {
            Topmost = true, AllowsTransparency = true, WindowStyle = WindowStyle.None, Opacity = 0,
            ShowActivated = false, ShowInTaskbar = false,
        };
        try
        {
            Assert.False(Prompt.BuildShell(owner: null, "Not saved", out _, out _).Topmost);
            popout.Show();
            Assert.True(Prompt.BuildShell(owner: null, "Not saved", out _, out _).Topmost);
        }
        finally
        {
            popout.Close();
        }
    });

    [Fact]
    public void PlayerWindow_accent_only_update_preserves_behavior_settings() => StaTestThread.Invoke(() =>
    {
        var w = new PlayerWindow(
            environment: null!,
            url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false,
            placement: null,
            defaultWidth: 960,
            defaultHeight: 540,
            accentColor: "#38D996",
            fadeDelayMs: 2200,
            constantWindowOpacity: 0.72,
            idleWindowOpacity: 0.48,
            stripAutoHide: true);

        w.ApplyAccent("#A78BFA");

        var pin = (ToggleButton)w.FindName("PinToggle")!;
        var fade = (ToggleButton)w.FindName("FadeToggle")!;
        Assert.Equal(Color.FromRgb(0xA7, 0x8B, 0xFA), ((SolidColorBrush)ToggleAccent.GetCheckedBrush(pin)!).Color);
        Assert.Same(ToggleAccent.GetCheckedBrush(pin), ToggleAccent.GetCheckedBrush(fade));
        Assert.Equal(TimeSpan.FromMilliseconds(2200), w.FadeIdleDelayForTests);
        Assert.Equal((0.72, 0.48), w.WindowOpacityLevelsForTests);
        Assert.True(w.StripAutoHideForTests);
    });

    [Fact]
    public void PlayerWindow_sync_poll_is_generation_bound_single_flight_and_success_gated() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();

        var failedGeneration = w.BeginNavigationForTests();
        Assert.False(w.IsSyncTimerRunningForTests);
        Assert.True(w.CompleteNavigationForTests(failedGeneration, succeeded: false));
        Assert.False(w.IsSyncTimerRunningForTests);   // failed normal navigation never polls
        Assert.False(w.TryBeginSyncPollForTests(out _));

        var readyGeneration = w.BeginNavigationForTests();
        Assert.True(w.CompleteNavigationForTests(readyGeneration, succeeded: true));
        Assert.True(w.IsSyncTimerRunningForTests);
        Assert.True(w.TryBeginSyncPollForTests(out var pollGeneration));
        Assert.False(w.TryBeginSyncPollForTests(out _));   // the async tick is single-flight

        var replacementGeneration = w.BeginNavigationForTests();
        Assert.False(w.IsSyncTimerRunningForTests);        // navigation start stops polling
        Assert.False(w.IsSyncPollCurrentForTests(pollGeneration));
        Assert.False(w.CompleteNavigationForTests(readyGeneration, succeeded: true));
        Assert.False(w.IsSyncTimerRunningForTests);        // stale completion cannot restart it
        w.EndSyncPollForTests();

        Assert.True(w.CompleteNavigationForTests(replacementGeneration, succeeded: true));
        Assert.True(w.IsSyncTimerRunningForTests);
        w.Close();
        Assert.True(w.IsClosingForTests);
        Assert.False(w.IsSyncTimerRunningForTests);
        Assert.False(w.TryBeginSyncPollForTests(out _));
    });

    [Fact]
    public async Task Runtime_deadline_starts_a_contended_single_flight_factory_on_the_ui_thread()
    {
        using var gate = new SemaphoreSlim(0, 1);
        Task<string>? queued = null;
        var dispatcherThreadId = -1;
        var factoryThreadId = -1;

        StaTestThread.Invoke(() =>
        {
            dispatcherThreadId = Environment.CurrentManagedThreadId;
            queued = AsyncOperationDeadline.RunSingleFlightAsync(
                gate,
                () =>
                {
                    factoryThreadId = Environment.CurrentManagedThreadId;
                    return Task.FromResult("completed");
                },
                TimeSpan.FromSeconds(2));
        });

        gate.Release();
        Assert.Equal("completed", await queued!.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(dispatcherThreadId, factoryThreadId);
    }

    [Fact]
    public void PlayerWindow_close_invalidates_an_in_flight_bridge_initialization() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var generation = w.BeginPlayerInitializationForTests();

        Assert.True(w.IsPlayerInitializationCurrentForTests(generation));
        var replacementGeneration = w.BeginPlayerInitializationForTests();
        Assert.False(w.IsPlayerInitializationCurrentForTests(generation));
        Assert.True(w.IsPlayerInitializationCurrentForTests(replacementGeneration));
        w.Close();

        Assert.False(w.IsPlayerInitializationCurrentForTests(replacementGeneration));
    });

    [Fact]
    public void Reset_clears_dirty_ui_without_a_live_browser() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        var pin = (ToggleButton)w.FindName("PinToggle")!;

        // Drive a dirty pre-state so the assertions prove the reset TRANSITION, not the
        // already-true fresh-construction defaults. (Setting IsChecked programmatically does not
        // fire the Click handler; making a profile active opens nothing, so no navigation.)
        w.ReplaceSettingsForTests(new AppSettings
        {
            ActiveProfileName = "Lo-fi",
            Profiles = { new Profile { Name = "Lo-fi", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" } },
        });
        pin.IsChecked = true;
        var profiles = (TextBlock)w.FindName("ProfilesButtonText")!;
        Assert.Equal("Lo-fi", profiles.Text);
        Assert.True(pin.IsChecked);

        // CoreWebView2 is null because the window is never shown (Loaded never runs).
        var ex = Record.Exception(() => w.ApplyResetState());

        Assert.Null(ex);
        Assert.Equal("Profiles", profiles.Text);                    // profiles cleared by reset
        Assert.False(pin.IsChecked);                                // pin turned off by reset
        Assert.Null(w.PendingUrlForTests);                          // reset queued no navigation
        Assert.Null(((WebView2)w.FindName("Browser")!).Source);     // browser source untouched
    });

    [Fact]
    public void Prompt_dialogs_are_borderless_dark() => StaTestThread.Invoke(() =>
    {
        // The themed dialogs are built in code (no XAML), so the markup suite can't guard them.
        // Lock the borderless-dark invariants so they can't silently regress to a light chrome.
        var win = Prompt.BuildShell(owner: null, title: "Test title", out var body, out _);
        Assert.Equal(WindowStyle.None, win.WindowStyle);
        Assert.False(win.AllowsTransparency);
        Assert.False(win.UseLayoutRounding);   // the "rounding = 0" guard also covers code-built dialogs
        Assert.Equal(ResizeMode.NoResize, win.ResizeMode);
        Assert.False(win.ShowInTaskbar);
        Assert.Same(Application.Current.Resources["AppBackground"], win.Background);
        Assert.NotNull(body);

        // 0px inner border > dock panel > [draggable title bar with a CloseIconButton, on whole pixels, body].
        var border = Assert.IsType<Border>(win.Content);
        Assert.Equal(new Thickness(0), border.BorderThickness);
        var dock = Assert.IsType<DockPanel>(border.Child);
        var bar = Assert.IsType<Grid>(Assert.IsType<SharpBorder>(dock.Children[0]).Child);
        var close = Assert.Single(bar.Children.OfType<Button>(),
            b => ReferenceEquals(b.Style, Application.Current.Resources["CloseIconButton"]));

        // Code-built and icon-only: the markup a11y sweep can't see it, so pin the UIA name here.
        Assert.False(string.IsNullOrWhiteSpace(
            System.Windows.Automation.AutomationProperties.GetName(close)),
            "Prompt close button is missing an automation name.");
    });

    [Fact]
    public void Popout_action_state_flips_label_tooltip_and_uia_name_together() => StaTestThread.Invoke(() =>
    {
        // Q-6: while a popout is open the primary action returns playback, and
        // the accessible name must flip in the same code path as the label.
        var w = new MainWindow();
        var btn = (Button)w.FindName("PopOutButton")!;
        var icon = (TextBlock)w.FindName("PopOutButtonIcon")!;
        var label = (TextBlock)w.FindName("PopOutButtonText")!;
        var show = (Button)w.FindName("ShowPopoutButton")!;
        w.SourceAddressChangedForTests("https://www.youtube.com/watch?v=dQw4w9WgXcQ");

        w.ApplyPopoutActionState(hasPlayer: true);
        Assert.Equal("Bring video back", label.Text);
        Assert.Equal("\uE73F", icon.Text);
        Assert.Equal("Bring video back", System.Windows.Automation.AutomationProperties.GetName(btn));
        Assert.Contains("Return playback", (string)btn.ToolTip);
        Assert.Equal(Visibility.Visible, show.Visibility);

        w.ApplyPopoutActionState(hasPlayer: false);
        Assert.Equal("Pop out video", label.Text);
        Assert.Equal("\uE8A7", icon.Text);
        Assert.Equal("Pop out video", System.Windows.Automation.AutomationProperties.GetName(btn));
        Assert.Contains("Pop out", (string)btn.ToolTip);
        Assert.Equal(Visibility.Collapsed, show.Visibility);
    });

    [Fact]
    public void Source_toolbar_tiers_collapse_only_what_the_tier_names() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        var icon = (TextBlock)w.FindName("PopOutButtonIcon")!;
        var label = (TextBlock)w.FindName("PopOutButtonText")!;
        var title = (TextBlock)w.FindName("TitleText")!;
        var tag = (TextBlock)w.FindName("ChannelTag")!;
        var brand = (FrameworkElement)w.FindName("SourceBrandGroup")!;
        var profiles = (Button)w.FindName("ProfilesButton")!;

        w.ApplyChannelTitleForTests(PiPlayChannel.Stable);

        w.ApplySourceToolbarTier(SourceToolbarTier.Full);
        Assert.Equal(Visibility.Visible, label.Visibility);
        Assert.Equal(Visibility.Visible, title.Visibility);
        Assert.Equal(Visibility.Visible, tag.Visibility);   // "Stable" tag rides along in Full
        Assert.Equal(Visibility.Visible, brand.Visibility);
        Assert.Equal(204, profiles.Width);
        Assert.Equal(new Thickness(0, 0, 8, 0), icon.Margin);

        w.ApplySourceToolbarTier(SourceToolbarTier.Compact);
        Assert.Equal(Visibility.Collapsed, label.Visibility);
        Assert.Equal(Visibility.Visible, title.Visibility);
        Assert.Equal(Visibility.Visible, tag.Visibility);
        Assert.Equal(new Thickness(0), icon.Margin);
        Assert.Equal(164, profiles.Width);

        w.ApplySourceToolbarTier(SourceToolbarTier.Narrow);
        Assert.Equal(Visibility.Collapsed, title.Visibility);
        Assert.Equal(Visibility.Collapsed, tag.Visibility);   // the tag must fold with the title
        Assert.Equal(Visibility.Visible, brand.Visibility);
        Assert.Equal(164, profiles.Width);

        w.ApplySourceToolbarTier(SourceToolbarTier.Tight);
        Assert.Equal(Visibility.Collapsed, brand.Visibility);
        Assert.Equal(132, profiles.Width);

        w.ApplyChannelTitleForTests(PiPlayChannel.Default);
        w.ApplySourceToolbarTier(SourceToolbarTier.Full);
        Assert.Equal(Visibility.Collapsed, tag.Visibility);   // Default never shows a channel tag
    });

    [Fact]
    public void Header_brand_text_stays_PiPlay_and_the_long_channel_title_becomes_its_tooltip() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        var title = (TextBlock)w.FindName("TitleText")!;
        var tag = (TextBlock)w.FindName("ChannelTag")!;
        var brand = (FrameworkElement)w.FindName("SourceBrandGroup")!;

        w.ApplyChannelTitleForTests(PiPlayChannel.Default);
        Assert.Equal("PiPlay", title.Text);
        Assert.Equal(Visibility.Collapsed, tag.Visibility);
        Assert.Null(brand.ToolTip);

        w.ApplyChannelTitleForTests(PiPlayChannel.Stable);
        Assert.Equal("PiPlay", title.Text);                       // never the long channel title
        Assert.Equal("Stable", tag.Text);
        Assert.Contains("Stable", (string)w.Title);               // the OS title keeps the full identity
        Assert.Contains("Stable", (string)tag.ToolTip!);          // and it rides the brand as a tooltip
        Assert.Contains("Stable", (string)brand.ToolTip!);
    });

    public static IEnumerable<object[]> HeaderWidthsAndChannels() =>
        from width in new[] { 760, 800, 840, 860, 900, 960, 980, 1040, 1180 }
        from channel in new[] { PiPlayChannel.Default, PiPlayChannel.Stable }
        from theme in new[] { "sharp-dark", "minimal", "soft-glass" }
        select new object[] { width, channel, theme };

    [Theory]
    [MemberData(nameof(HeaderWidthsAndChannels))]
    public void Source_header_keeps_a_usable_url_box_at_every_width_density_and_channel(
        double width, PiPlayChannel channel, string themeId) => StaTestThread.Invoke(() =>
    {
        // M-7: collapse tiers must come from what the header needs at this density/channel, not from
        // fixed width breakpoints. At every width from the 760 minimum up, the URL box keeps at least
        // 140 DIP and the caption buttons stay inside the toolbar.
        var settings = new AppSettings();
        settings.Theme.ThemeId = themeId;
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        var w = new MainWindow(settings);
        // The channel is injected, not PIPLAY_CHANNEL: AppChannel.Current reads that variable on every
        // access, so setting it here could race parallel tests.
        w.ApplyChannelTitleForTests(channel);
        w.ApplySourceToolbarLayout(width);

        var toolbar = (Grid)w.FindName("SourceToolbar")!;
        toolbar.Measure(new Size(width, 52));
        toolbar.Arrange(new Rect(0, 0, width, 52));

        var url = (TextBox)w.FindName("UrlBox")!;
        Assert.True(url.ActualWidth >= 140,
            $"{channel} {themeId} @{width}: URL box is {url.ActualWidth:0} DIP, below the 140 DIP floor.");

        var close = (Button)w.FindName("CloseButton")!;
        var closeRight = close.TransformToAncestor(toolbar).Transform(new Point(close.ActualWidth, 0)).X;
        Assert.True(closeRight <= width + 0.5,
            $"{channel} {themeId} @{width}: close button ends {closeRight:0} DIP in, past the window edge.");
    });

    public static IEnumerable<object[]> HeaderThemeSwitches() =>
        from width in Enumerable.Range(0, 35).Select(i => 760 + i * 10)   // 760 .. 1100 in 10 DIP steps
        from toThemeId in new[] { "minimal", "soft-glass" }
        from livePreview in new[] { false, true }
        select new object[] { width, toThemeId, livePreview };

    /// <summary>
    /// Seen on a real desktop, never in an off-screen render: a pinned Source window 827 DIP wide on the
    /// Stable channel fell to the tightest tier (no brand, profile list squeezed to 96 DIP) while the
    /// address box had 266 DIP to spare. The "• Pinned" hint sits in the brand column, and it made the
    /// narrow tier miss by a few DIP. The hint must step away before the brand does, so a pinned window
    /// needs exactly the width an unpinned one does.
    /// </summary>
    [Fact]
    public void Pinned_source_header_needs_no_more_width_than_an_unpinned_one() => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings();
        settings.Theme.ThemeId = "sharp-dark";
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        var w = new MainWindow(settings);
        w.ApplyChannelTitleForTests(PiPlayChannel.Stable);   // the widest brand: title plus "Stable" tag
        var brand = (FrameworkElement)w.FindName("SourceBrandGroup")!;
        var hint = (TextBlock)w.FindName("PinnedHint")!;
        var profiles = (Button)w.FindName("ProfilesButton")!;

        // The narrowest width at which the unpinned header is not tight, found by asking the header itself.
        double? edge = null;
        for (var width = 700; width <= 1180 && edge is null; width++)
        {
            w.ApplySourceToolbarLayout(width);
            if (w.ToolbarTierForTests != SourceToolbarTier.Tight) edge = width;
        }
        Assert.NotNull(edge);

        ((ToggleButton)w.FindName("PinToggle")!).IsChecked = true;   // the Checked wiring pins the window

        w.ApplySourceToolbarLayout(1180);
        Assert.Equal(Visibility.Visible, hint.Visibility);           // room to spare: the hint shows

        w.ApplySourceToolbarLayout(edge.Value);
        Assert.NotEqual(SourceToolbarTier.Tight, w.ToolbarTierForTests);
        Assert.Equal(Visibility.Visible, brand.Visibility);          // the brand icon stays
        Assert.Equal(Visibility.Collapsed, hint.Visibility);         // the hint went first
        Assert.Equal(164, profiles.Width);
    });

    /// <summary>
    /// M-7, the half a resize never covers: switching the theme re-measures the header's fixed columns
    /// at the new density while the window keeps its width, so no SizeChanged follows and the tier picked
    /// for the old density goes stale — the wider columns then run under the URL box. Both theme paths
    /// (the live preview from Settings, and an accepted apply) must re-pick the tier.
    /// </summary>
    [Theory]
    [MemberData(nameof(HeaderThemeSwitches))]
    public void Source_header_re_picks_its_tier_when_the_theme_changes_at_an_unchanged_width(
        double width, string toThemeId, bool livePreview) => StaTestThread.Invoke(() =>
    {
        static AppSettings Themed(string themeId)
        {
            var settings = new AppSettings();
            settings.Theme.ThemeId = themeId;
            return settings;
        }

        var fromSettings = Themed("sharp-dark");
        ThemeResourceApplier.Apply(Application.Current.Resources, fromSettings.Theme);
        var w = new MainWindow(fromSettings);
        w.ApplySourceToolbarLayout(width);
        var toolbar = (Grid)w.FindName("SourceToolbar")!;
        LayOutHeader(toolbar, width);
        // That first layout queued a SizeChanged, which WPF delivers on a later dispatcher pass. Deliver
        // it now, while the old theme is still applied: in the app it fired at startup, long before
        // Settings opens, and letting it land after the switch would re-pick the tier and hide the gap.
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);

        if (livePreview) w.PreviewThemeForTests(new SettingsWindow(isBrowserReady: true, themeId: toThemeId));
        else w.ReplaceSettingsForTests(Themed(toThemeId));
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);   // let a deferred re-tier run
        LayOutHeader(toolbar, width);

        AssertHeaderFits(w, toolbar, width, $"{toThemeId} (preview: {livePreview}) @{width}");
    });

    public static IEnumerable<object[]> HeaderPinSwitches() =>
        from themeId in new[] { "sharp-dark", "minimal", "soft-glass" }
        from channel in new[] { PiPlayChannel.Default, PiPlayChannel.Stable }
        from tier in new[] { nameof(SourceToolbarTier.Full), nameof(SourceToolbarTier.Compact) }   // the two that show the hint
        select new object[] { themeId, channel, tier };

    /// <summary>
    /// The other half a resize never covers: switching Pin shows or hides the "• Pinned" hint while the
    /// window keeps its width, so no SizeChanged follows. At the narrowest width of a tier the hint
    /// (about 53 DIP) has no room there, and the address box was clipped to under 90 DIP until the next
    /// resize. Switching Pin off again must give back the tier the unpinned header had. The pin is
    /// switched through the real toggle and no layout call follows it.
    /// </summary>
    [Theory]
    [MemberData(nameof(HeaderPinSwitches))]
    public void Source_header_re_picks_its_tier_when_Pin_is_switched_at_an_unchanged_width(
        string themeId, PiPlayChannel channel, string tierName) => StaTestThread.Invoke(() =>
    {
        var tier = Enum.Parse<SourceToolbarTier>(tierName);   // the enum is internal; the case carries its name
        var settings = new AppSettings();
        settings.Theme.ThemeId = themeId;
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        var w = new MainWindow(settings);
        w.ApplyChannelTitleForTests(channel);
        var toolbar = (Grid)w.FindName("SourceToolbar")!;
        var pin = (ToggleButton)w.FindName("PinToggle")!;

        // The narrowest width at which the unpinned header picks this tier, found by asking the header.
        double? edge = null;
        for (var width = 700; width <= 1700 && edge is null; width++)
        {
            w.ApplySourceToolbarLayout(width);
            if (w.ToolbarTierForTests == tier) edge = width;
        }
        Assert.NotNull(edge);
        var at = edge.Value;
        var label = $"{themeId}/{channel}/{tier} @{at}";

        LayOutHeader(toolbar, at);
        // Deliver the SizeChanged that first layout queued now, as an open window had it long before.
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
        Assert.Equal(tier, w.ToolbarTierForTests);

        pin.IsChecked = true;
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
        LayOutHeader(toolbar, at);
        AssertHeaderFits(w, toolbar, at, label + " pinned");

        pin.IsChecked = false;
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
        LayOutHeader(toolbar, at);
        Assert.Equal(tier, w.ToolbarTierForTests);
        AssertHeaderFits(w, toolbar, at, label + " unpinned again");
    });

    public static IEnumerable<object[]> HeaderPopoutSwitches() =>
        from themeId in new[] { "sharp-dark", "minimal", "soft-glass" }
        from channel in new[] { PiPlayChannel.Default, PiPlayChannel.Stable }
        select new object[] { themeId, channel };

    /// <summary>
    /// The same gap once more: an open Popout adds the Show Popout button and a longer label, and no
    /// resize follows. Checked where it is tightest: at the narrowest width of each tier and at the
    /// smallest window. When the Popout closes, the header must be back on the tier it had.
    /// </summary>
    [Theory]
    [MemberData(nameof(HeaderPopoutSwitches))]
    public void Source_header_re_picks_its_tier_when_the_Popout_opens_and_closes_at_an_unchanged_width(
        string themeId, PiPlayChannel channel) => StaTestThread.Invoke(() =>
    {
        var settings = new AppSettings();
        settings.Theme.ThemeId = themeId;
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        var w = new MainWindow(settings);
        w.ApplyChannelTitleForTests(channel);
        var toolbar = (Grid)w.FindName("SourceToolbar")!;

        var edges = new Dictionary<SourceToolbarTier, double>();
        for (var width = 760; width <= 1700 && !edges.ContainsKey(SourceToolbarTier.Full); width++)
        {
            w.ApplySourceToolbarLayout(width);
            edges.TryAdd(w.ToolbarTierForTests, width);
        }

        foreach (var (tier, at) in edges)
        {
            w.ApplySourceToolbarLayout(at);
            LayOutHeader(toolbar, at);
            // Deliver the SizeChanged that layout queued now, as an open window had it long before.
            w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
            Assert.Equal(tier, w.ToolbarTierForTests);

            w.ApplyPopoutActionState(hasPlayer: true);
            w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
            LayOutHeader(toolbar, at);
            AssertHeaderFits(w, toolbar, at, $"{themeId}/{channel}/{tier} @{at} popped out");

            w.ApplyPopoutActionState(hasPlayer: false);
            w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);
            LayOutHeader(toolbar, at);
            Assert.Equal(tier, w.ToolbarTierForTests);
        }
    });

    // The test window is never shown, so play the layout pass an open window runs: the whole header
    // is re-measured and arranged at the same width.
    private static void LayOutHeader(Grid toolbar, double atWidth)
    {
        static void Invalidate(UIElement element)
        {
            element.InvalidateMeasure();
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            {
                if (VisualTreeHelper.GetChild(element, i) is UIElement child) Invalidate(child);
            }
        }
        Invalidate(toolbar);
        toolbar.Measure(new Size(atWidth, 52));
        toolbar.Arrange(new Rect(0, 0, atWidth, 52));
    }

    // The address box keeps its floor and ends before the profile group; the close button is inside.
    private static void AssertHeaderFits(MainWindow w, Grid toolbar, double width, string label)
    {
        var url = (TextBox)w.FindName("UrlBox")!;
        var urlRight = url.TransformToAncestor(toolbar).Transform(new Point(url.ActualWidth, 0)).X;
        var profiles = (FrameworkElement)w.FindName("SourceProfileGroup")!;
        var profilesLeft = profiles.TransformToAncestor(toolbar).Transform(new Point(0, 0)).X;
        Assert.True(urlRight <= profilesLeft + 0.5,
            $"{label}: the URL box ends {urlRight:0} DIP in but the profile group starts at {profilesLeft:0}, "
            + "so the address box is cut off or covered.");
        Assert.True(url.ActualWidth >= 140, $"{label}: URL box is {url.ActualWidth:0} DIP, below the 140 DIP floor.");
        // The box keeps its size in a column that is too narrow for it, and WPF cuts off the rest.
        var room = toolbar.ColumnDefinitions[Grid.GetColumn(url)].ActualWidth;
        Assert.True(LayoutInformation.GetLayoutClip(url) is null,
            $"{label}: the URL box is cut off at its right end, with {room:0.0} DIP for its column.");

        var close = (Button)w.FindName("CloseButton")!;
        var closeRight = close.TransformToAncestor(toolbar).Transform(new Point(close.ActualWidth, 0)).X;
        Assert.True(closeRight <= width + 0.5, $"{label}: close button ends {closeRight:0} DIP in, past the window edge.");
    }

    [Fact]
    public void Source_placeholder_surfaces_and_clears_the_fallback_note() => StaTestThread.Invoke(() =>
    {
        // A FallbackReason (today: a malformed playlist link) rides the placeholder (Q-6) and must
        // be cleared with it so a stale note can't survive into the next popout.
        var w = new MainWindow();
        var note = (TextBlock)w.FindName("PlaceholderNoteText")!;

        w.ShowSourcePlaceholder(true, "That playlist link couldn't be read - popped out the current video.");
        Assert.Equal(Visibility.Visible, note.Visibility);
        Assert.Contains("playlist link", note.Text);

        w.ShowSourcePlaceholder(true);   // no reason this time
        Assert.Equal(Visibility.Collapsed, note.Visibility);
        Assert.Equal(string.Empty, note.Text);

        w.ShowSourcePlaceholder(false);
        Assert.Equal(Visibility.Collapsed, note.Visibility);
    });

    [Fact]
    public void DarkTextBox_template_applies_and_resolves_part_content_host() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        var url = (TextBox)w.FindName("UrlBox")!;
        url.Measure(new Size(400, 32));
        url.Arrange(new Rect(0, 0, 400, 32));
        url.ApplyTemplate();
        Assert.NotNull(url.Template);
        Assert.NotNull(url.Template.FindName("PART_ContentHost", url));
    });

    // --- Player window minimum size ---

    [Fact]
    public void PlayerWindow_uses_normal_minimum_size_by_default() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Assert.Equal(PlayerWindow.NormalMinWidth, w.MinWidth);
        Assert.Equal(PlayerWindow.NormalMinHeight, w.MinHeight);
    });

    /// <summary>
    /// The intensity slider previews live, and the preview is VISUAL-ONLY: it must never write to
    /// settings, or dismissing Settings without applying could not revert it.
    /// </summary>
    [Fact]
    public void MainWindow_previews_accent_intensity_without_persisting_it() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        try
        {
            // Intensity 0 = the accent paints only the primary action: toolbar glyphs are ordinary text.
            var textPrimary = ThemeColors.ParseColor(ThemeCatalog.PresetFor("sharp-dark").Palette.TextPrimary);
            w.ReplaceSettingsForTests(new AppSettings { Theme = new ThemeSettings { AccentIntensity = 0 } });
            Assert.Equal(0, w.EffectiveAccentIntensityForTests);
            Assert.Equal(textPrimary, ((SolidColorBrush)Application.Current.Resources["AccentChromeGlyph"]).Color);

            var settings = new AppSettings { Theme = new ThemeSettings { AccentIntensity = 100 } };
            w.ReplaceSettingsForTests(settings);
            var fullReach = ((SolidColorBrush)Application.Current.Resources["AccentChromeGlyph"]).Color;

            // Drag the dial to 0. An intensity-only move must repaint even though the accent never
            // changed — if the two preview channels did not travel as a pair, the slider would look dead.
            w.QueueAccentIntensityPreviewForTests(0);
            w.FlushAccentPreviewForTests();

            Assert.Equal(textPrimary, ((SolidColorBrush)Application.Current.Resources["AccentChromeGlyph"]).Color);
            Assert.Equal(100, settings.Theme.AccentIntensity);   // previewed, NOT persisted

            // Dismiss without applying: rendering follows persisted state again.
            w.CancelQueuedAccentPreviewForTests();
            w.RevertPreviewedAccentForTests();

            Assert.Equal(100, w.EffectiveAccentIntensityForTests);
            Assert.Equal(fullReach, ((SolidColorBrush)Application.Current.Resources["AccentChromeGlyph"]).Color);
        }
        finally
        {
            w.CancelQueuedAccentPreviewForTests();
            w.ReplaceSettingsForTests(new AppSettings());
        }
    });

    [Fact]
    public void MainWindow_live_preview_accepts_mid_tone_colors_and_ignores_invalid_hex() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.ReplaceSettingsForTests(new AppSettings());
        var resolved = ThemeColors.DeriveAccentSet(
            w.ResolvedAccentColorForTests, ThemeCatalog.PresetFor("sharp-dark")).Primary;
        try
        {
            w.LivePreviewAccent("#787878");
            var previewed = ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color;
            // The mid tone is below 3:1 on the hover surface, so the preview shows it nudged to the
            // smallest white mix that clears the gate (see ThemeColors.EnsureContrast).
            Assert.Equal(ThemeColors.ParseColor("#7D7D7D"), previewed);

            var ex = Record.Exception(() => w.LivePreviewAccent("not-a-color"));
            Assert.Null(ex);
            Assert.Equal(previewed, ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color);

            w.RevertPreviewedAccentForTests();
            Assert.Equal(resolved, ((SolidColorBrush)Application.Current.Resources["AccentPrimary"]).Color);
        }
        finally
        {
            w.RevertPreviewedAccentForTests();   // restore the App accent (avoid cross-test pollution)
        }
    });

    [Fact]
    public void SettingsWindow_reflects_and_toggles_focused_presentation() => StaTestThread.Invoke(() =>
    {
        var on = new SettingsWindow(isBrowserReady: true, focusedPresentation: true);
        Assert.True(on.FocusedPresentation);
        Assert.True(((ToggleButton)on.FindName("FocusedViewCard")!).IsChecked);
        Assert.False(on.AppearanceChanged, "Seeding Focused presentation must not mark settings dirty.");

        var standard = new SettingsWindow(isBrowserReady: true);
        Assert.False(standard.FocusedPresentation);
        var card = (ToggleButton)standard.FindName("FocusedViewCard")!;
        Assert.False(card.IsChecked);

        card.IsChecked = true;

        Assert.True(standard.FocusedPresentation);
        Assert.True(standard.AppearanceChanged);
    });

    // --- Settings is bounded + scrollable ---

    [Fact]
    public void SettingsWindow_repositions_at_load_after_owner_assignment() => StaTestThread.Invoke(() =>
    {
        var owner = new Window { Width = 240, Height = 200 };
        var parent = new WindowInteropHelper(owner).EnsureHandle();
        var w = new SettingsWindow(isBrowserReady: false) { Owner = owner };
        try
        {
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            var work = PrimaryMonitor().rcWork;
            Assert.True(SetWindowPos(parent, IntPtr.Zero, work.Left, work.Top, 240, 200, SWP_NOACTIVATE | SWP_NOZORDER));
            Assert.True(SetWindowPos(hwnd, IntPtr.Zero, work.Left + 100, work.Top + 100, 0, 0,
                SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER));
            w.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.True(GetWindowRect(hwnd, out var placed));
            Assert.Equal(work.Left, placed.Left);
            Assert.Equal(work.Top, placed.Top);
            Assert.InRange(placed.Bottom, work.Top + 1, work.Bottom);
            Assert.InRange(placed.Right, work.Left + 1, work.Right);
        }
        finally
        {
            w.Close();
            owner.Close();
        }
    });

    [Fact]
    public void SettingsWindow_height_is_bounded_by_the_work_area() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true);

        // Pin the exact clamp derivation: work area less the margin, with the usability floor —
        // the floor WINS on a sub-468px work area, so asserting "<= work area" outright would
        // self-contradict the floor there (review finding 2026-06-11).
        Assert.True(double.IsFinite(w.MaxHeight), "Settings MaxHeight must be bounded.");
        Assert.Equal(Math.Max(420, SystemParameters.WorkArea.Height - 48), w.MaxHeight);
        // Frame model: fixed launch Height under the clamp.
        Assert.True(w.Height <= w.MaxHeight, $"Launch Height {w.Height} exceeds the clamp {w.MaxHeight}.");
        Assert.True(w.MinHeight > 0, "The dialog must declare a usable MinHeight.");
        Assert.IsType<ScrollViewer>(w.FindName("SettingsScroll"));
    });

    // --- Whole-window opacity (spec 7.3) ---

    [Fact]
    public void SettingsWindow_reflects_and_updates_window_opacity() => StaTestThread.Invoke(() =>
    {
        var w = new SettingsWindow(isBrowserReady: true, activeOpacityOverride: 0.8, idleOpacityOverride: 0.6);

        Assert.Equal(0.8, w.EffectiveActiveOpacity);
        Assert.Equal(0.6, w.IdleWindowOpacity);
        Assert.Equal(80, ((Slider)w.FindName("ActiveOpacitySlider")!).Value);
        Assert.Equal(60, ((Slider)w.FindName("IdleOpacitySlider")!).Value);
        Assert.False(w.AppearanceChanged);   // seeding the sliders must not count as a user change

        (double Constant, double Idle)? preview = null;
        w.OpacityPreviewChanged += (c, i) => preview = (c, i);
        ((Slider)w.FindName("IdleOpacitySlider")!).Value = 45;

        Assert.True(w.AppearanceChanged);
        Assert.Equal(0.45, w.IdleWindowOpacity);
        Assert.Equal((0.8, 0.45), preview);
    });

    [Fact]
    public void SettingsWindow_preserves_hand_edited_sub_floor_opacity_until_the_slider_moves() => StaTestThread.Invoke(() =>
    {
        // Spec 7.3 explicit unlock: a hand-edited 0.25 displays clamped at the 45% slider floor
        // but must survive an unrelated settings change untouched.
        var w = new SettingsWindow(isBrowserReady: true, activeOpacityOverride: 0.25, idleOpacityOverride: 1.0);

        Assert.Equal(45, ((Slider)w.FindName("ActiveOpacitySlider")!).Value);
        Assert.Equal(0.25, w.EffectiveActiveOpacity);

        ((Slider)w.FindName("IdleOpacitySlider")!).Value = 70;   // user touches only the idle slider
        Assert.Equal(0.25, w.EffectiveActiveOpacity);             // the unlock survives
        Assert.Equal(0.7, w.IdleWindowOpacity);

        ((Slider)w.FindName("ActiveOpacitySlider")!).Value = 50; // moving THE slider replaces it
        Assert.Equal(0.5, w.EffectiveActiveOpacity);
    });

    [Fact]
    public void PlayerWindow_records_normalized_window_opacity_levels() => StaTestThread.Invoke(() =>
    {
        var w = new PlayerWindow(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540,            constantWindowOpacity: 0.8, idleWindowOpacity: 5.0);

        Assert.Equal((0.8, 1.0), w.WindowOpacityLevelsForTests);   // junk idle reset by the policy

        w.ApplyWindowOpacity(0.6, 0.45);
        Assert.Equal((0.6, 0.45), w.WindowOpacityLevelsForTests);
    });

    [Fact]
    public void PlayerWindow_opacity_idle_state_is_safe_without_an_hwnd() => StaTestThread.Invoke(() =>
    {
        // Never shown: entering/leaving the opacity idle state must not start the hover poll or
        // touch native state (the SourceInitialized hook owns the first real application).
        var w = NewPlayer();
        var ex = Record.Exception(() =>
        {
            w.EnterWindowOpacityIdleForTests();
            Assert.True(w.IsWindowOpacityIdleForTests);
            Assert.False(w.IsOpacityHoverPollRunningForTests);
        });
        Assert.Null(ex);
    });

    [Fact]
    public void Window_opacity_applier_engages_a_real_hwnd_and_disengages_cleanly() => StaTestThread.Invoke(() =>
    {
        // Real HWND (the BorderlessWindowHelper test recipe): the guard subclass must hold the
        // layered bit against WPF's HwndTarget strip, and 1.0 must restore the pristine exstyle.
        var w = new Window
        {
            Width = 240, Height = 160, Left = 100, Top = 100,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.CanResize,
            AllowsTransparency = false, Opacity = 0, ShowActivated = false, ShowInTaskbar = false,
        };
        var hwnd = new WindowInteropHelper(w).EnsureHandle();

        // Acceptance criterion 1: feature-off calls on a pristine window are a strict no-op —
        // no tracking state, no subclass-driven exstyle change (Null target proves never tracked).
        var pristine = GetWindowLongPtrW(hwnd, -20).ToInt64();
        WindowOpacityApplier.SetCornerMode(hwnd, DwmCornerMode.Default);
        WindowOpacityApplier.Apply(hwnd, 1.0, animate: false);
        Assert.Null(WindowOpacityApplier.TargetAlphaForTests(hwnd));
        Assert.Equal(DwmCornerMode.Default, WindowOpacityApplier.CornerModeForTests(hwnd));
        Assert.Equal(pristine, GetWindowLongPtrW(hwnd, -20).ToInt64());

        // Engage BEFORE Show: production order (the popout's SourceInitialized runs inside Show),
        // so the bit + alpha must survive WPF's show-time style application.
        WindowOpacityApplier.Apply(hwnd, 0.6, animate: false);
        w.Show();
        Assert.True(WindowOpacityApplier.IsEngagedForTests(hwnd));
        Assert.Equal((byte)153, WindowOpacityApplier.TargetAlphaForTests(hwnd));
        Assert.Equal((byte)153, WindowOpacityApplier.CurrentAlphaForTests(hwnd));
        var ex = GetWindowLongPtrW(hwnd, -20).ToInt64();
        Assert.True((ex & 0x00080000) != 0, $"WS_EX_LAYERED missing from live exstyle 0x{ex:X} after Show.");
        Assert.True((ex & 0x00000020) == 0, $"WS_EX_TRANSPARENT set on live exstyle 0x{ex:X} (ADR-0006).");
        Assert.False(WindowOpacityApplier.LastExStyleWriteCarriedTransparentBitForTests(hwnd));

        // Spike finding 2: a wholesale exstyle rewrite that drops the bit (what WPF does during
        // move/size/topmost) must be defeated by the WM_STYLECHANGING forcing, not healed later.
        SetWindowLongPtrW(hwnd, -20, new IntPtr(ex & ~0x00080000));
        var afterHostileWrite = GetWindowLongPtrW(hwnd, -20).ToInt64();
        Assert.True((afterHostileWrite & 0x00080000) != 0,
            $"Guard failed to force WS_EX_LAYERED through a hostile rewrite: 0x{afterHostileWrite:X}.");
        w.Topmost = true;   // production-shaped stressor on the same path
        var afterTopmost = GetWindowLongPtrW(hwnd, -20).ToInt64();
        Assert.True((afterTopmost & 0x00080000) != 0, $"Topmost toggle dropped the bit: 0x{afterTopmost:X}.");

        WindowOpacityApplier.SetCornerMode(hwnd, DwmCornerMode.Round);
        Assert.Equal(DwmCornerMode.Round, WindowOpacityApplier.CornerModeForTests(hwnd));
        // Mode is theme/user data: every non-default mode (incl. an explicit Square override on a
        // previously-rounded window) lands and is tracked.
        WindowOpacityApplier.SetCornerMode(hwnd, DwmCornerMode.Square);
        Assert.Equal(DwmCornerMode.Square, WindowOpacityApplier.CornerModeForTests(hwnd));
        WindowOpacityApplier.SetCornerMode(hwnd, DwmCornerMode.SmallRound);
        Assert.Equal(DwmCornerMode.SmallRound, WindowOpacityApplier.CornerModeForTests(hwnd));
        // The reset transition is a real user path (corner style back to Theme on sharp-dark /
        // theme switched off soft-glass): Default on a MODIFIED window must land DWMWCP_DEFAULT,
        // not early-return — only the never-touched pristine case skips the write.
        WindowOpacityApplier.SetCornerMode(hwnd, DwmCornerMode.Default);
        Assert.Equal(DwmCornerMode.Default, WindowOpacityApplier.CornerModeForTests(hwnd));

        WindowOpacityApplier.Apply(hwnd, 1.0, animate: false);
        Assert.False(WindowOpacityApplier.IsEngagedForTests(hwnd));
        var restored = GetWindowLongPtrW(hwnd, -20).ToInt64();
        Assert.True((restored & 0x00080000) == 0, $"WS_EX_LAYERED still set after disengage: 0x{restored:X}.");

        // Re-engage after a disengage (the constant=1.0 + idle<1.0 cycle hits this every round trip).
        WindowOpacityApplier.Apply(hwnd, 0.45, animate: false);
        Assert.True(WindowOpacityApplier.IsEngagedForTests(hwnd));
        Assert.Equal((byte)115, WindowOpacityApplier.CurrentAlphaForTests(hwnd));
        var reengaged = GetWindowLongPtrW(hwnd, -20).ToInt64();
        Assert.True((reengaged & 0x00080000) != 0, $"Re-engage failed to land the bit: 0x{reengaged:X}.");
    });

    [Fact]
    public void Border_color_suppression_does_not_engage_the_opacity_guard() => StaTestThread.Invoke(() =>
    {
        // A window that only ever gets a DWM border-color write must stay "never tracked" for the
        // opacity guard: DWMWA_BORDER_COLOR is a DWM composition attribute, not a WS_EX_LAYERED/alpha
        // change, so SetBorderColor must not install the subclass or create a States entry — otherwise
        // the opacity no-op invariant (pristine exstyle, TargetAlpha null) breaks.
        WindowOpacityApplier.ResetBorderSuppressionForTests();   // deterministic "never recorded" baseline
        var w = new Window
        {
            Width = 240, Height = 160, Left = 100, Top = 100,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.CanResize,
            AllowsTransparency = false, Opacity = 0, ShowActivated = false, ShowInTaskbar = false,
        };
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        var pristine = GetWindowLongPtrW(hwnd, -20).ToInt64();

        // Never called → no recorded intent (mirrors the opacity TargetAlpha==null "never tracked" gate).
        Assert.Null(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));

        // Explicit highContrast keeps the assertion deterministic regardless of the host's setting.
        WindowOpacityApplier.SetBorderColor(hwnd, suppress: true, highContrast: false);
        Assert.True(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));

        // The border-color write perturbs no exstyle bit and engages no opacity tracking.
        Assert.Equal(pristine, GetWindowLongPtrW(hwnd, -20).ToInt64());
        Assert.Null(WindowOpacityApplier.TargetAlphaForTests(hwnd));
        Assert.False(WindowOpacityApplier.IsEngagedForTests(hwnd));

        // The "borders on" / restore path records not-suppressed.
        WindowOpacityApplier.SetBorderColor(hwnd, suppress: false, highContrast: false);
        Assert.False(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));

        // High Contrast keeps the system frame border as an accessibility boundary/focus cue.
        WindowOpacityApplier.SetBorderColor(hwnd, suppress: true, highContrast: true);
        Assert.False(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));

        w.Close();
    });

    [Fact]
    public void PlayerWindow_applies_active_and_idle_levels_through_the_applier() => StaTestThread.Invoke(() =>
    {
        // EnsureHandle fires SourceInitialized without Show: Loaded never runs, so WebView2 and
        // the network stay untouched, but the initial opacity application is real.
        var w = new PlayerWindow(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540,            constantWindowOpacity: 0.8, idleWindowOpacity: 0.6);
        var hwnd = new WindowInteropHelper(w).EnsureHandle();

        // SourceInitialized applied the ACTIVE level (the "appear at the configured level" hook).
        Assert.True(WindowOpacityApplier.IsEngagedForTests(hwnd));
        Assert.Equal(WindowOpacityPolicy.ToAlphaByte(0.8), WindowOpacityApplier.TargetAlphaForTests(hwnd));

        // Idle onset applies the idle level and arms the hover-restore poll (idle < active).
        w.EnterWindowOpacityIdleForTests();
        Assert.Equal(WindowOpacityPolicy.ToAlphaByte(0.6), WindowOpacityApplier.TargetAlphaForTests(hwnd));
        Assert.True(w.IsOpacityHoverPollRunningForTests);

        // Settings change while idle keeps applying the IDLE level (the live-preview path).
        w.ApplyWindowOpacity(0.7, 0.5);
        Assert.Equal(WindowOpacityPolicy.ToAlphaByte(0.5), WindowOpacityApplier.TargetAlphaForTests(hwnd));

        // Activity restores the active level; the probe keeps running while an idle dip is
        // configured (it must PREVENT the next idle onset during movement over the video).
        w.OnUserActivityForTests();
        Assert.False(w.IsWindowOpacityIdleForTests);
        Assert.Equal(WindowOpacityPolicy.ToAlphaByte(0.7), WindowOpacityApplier.TargetAlphaForTests(hwnd));
        Assert.True(w.IsOpacityHoverPollRunningForTests);

        // Turning the feature off stops the probe (defaults never run it).
        w.ApplyWindowOpacity(1.0, 1.0);
        Assert.False(w.IsOpacityHoverPollRunningForTests);

        w.Close();
    });

    [Fact]
    public void PlayerWindow_round_mode_applies_the_large_region_and_clears_it_for_square_or_maximized() =>
        StaTestThread.Invoke(() =>
        {
            WindowOpacityApplier.ResetBorderSuppressionForTests();
            var w = new PlayerWindow(
                environment: null!,
                url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                topmost: false,
                placement: null,
                defaultWidth: 960,
                defaultHeight: 540,
                dwmCornerMode: DwmCornerMode.Round,
                popoutCornerRadiusDip: 22)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 240,
                Top = 180,
            };

            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            Assert.Equal(DwmCornerMode.Round, WindowOpacityApplier.CornerModeForTests(hwnd));
            Assert.NotNull(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));
            w.ApplyCornerAppearance(DwmCornerMode.Round, 22); // re-evaluate after the manual position lands
            Assert.True(RoundedWindowRegionApplier.HasCustomRegionForTests(hwnd));
            Assert.False(RoundedWindowRegionApplier.IsPointVisibleForTests(hwnd, 0, 0));
            Assert.True(RoundedWindowRegionApplier.IsPointVisibleForTests(hwnd, 100, 100));

            w.ApplyCornerAppearance(DwmCornerMode.Square, 0);
            Assert.Equal(DwmCornerMode.Square, WindowOpacityApplier.CornerModeForTests(hwnd));
            Assert.False(RoundedWindowRegionApplier.HasCustomRegionForTests(hwnd));
            Assert.True(RoundedWindowRegionApplier.IsPointVisibleForTests(hwnd, 0, 0));

            w.WindowState = WindowState.Maximized;
            w.ApplyCornerAppearance(DwmCornerMode.Round, 22);
            Assert.Equal(DwmCornerMode.Round, WindowOpacityApplier.CornerModeForTests(hwnd));
            Assert.False(RoundedWindowRegionApplier.HasCustomRegionForTests(hwnd));

            w.WindowState = WindowState.Normal;
            w.ApplyCornerAppearance(DwmCornerMode.Round, 22);
            Assert.True(RoundedWindowRegionApplier.HasCustomRegionForTests(hwnd));
            w.Close();
        });

    [Fact]
    public void MainWindow_applies_the_theme_corner_mode_at_source_initialized() => StaTestThread.Invoke(() =>
    {
        WindowOpacityApplier.ResetBorderSuppressionForTests();
        var w = new MainWindow();
        w.ReplaceSettingsForTests(new AppSettings { Theme = new ThemeSettings { CornerStyle = "round" } });
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        Assert.Equal(DwmCornerMode.Round, WindowOpacityApplier.CornerModeForTests(hwnd));
        Assert.NotNull(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));
        w.Close();
    });

    [Fact]
    public void SettingsWindow_wears_the_pending_corner_style_on_its_own_hwnd() => StaTestThread.Invoke(() =>
    {
        // The dialog itself is the instant feedback surface for the corner-style row.
        WindowOpacityApplier.ResetBorderSuppressionForTests();
        var w = new SettingsWindow(isBrowserReady: true, cornerStyle: "round");
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        Assert.Equal(DwmCornerMode.Round, WindowOpacityApplier.CornerModeForTests(hwnd));
        Assert.NotNull(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));

        ((ToggleButton)w.FindName("CornerStyleSquareChip")!).IsChecked = true;
        Assert.Equal(DwmCornerMode.Square, WindowOpacityApplier.CornerModeForTests(hwnd));

        w.Close();
    });

    [Fact]
    public void Prompt_dialogs_wear_the_current_theme_corner_mode() => StaTestThread.Invoke(() =>
    {
        // Prompts are built outside the settings flow, so they read the applier's last-applied
        // mode — without this they would be the only differently-shaped dialog under a
        // round/square theme (adversarial review finding).
        var res = new ResourceDictionary();
        ThemeResourceApplier.Apply(res, new ThemeSettings { ThemeId = "soft-glass" });
        try
        {
            Assert.Equal(DwmCornerMode.Round, ThemeResourceApplier.CurrentDwmCorners);
            WindowOpacityApplier.ResetBorderSuppressionForTests();
            var shell = Prompt.BuildShell(owner: null, "Test", out _, out _);
            var hwnd = new WindowInteropHelper(shell).EnsureHandle();
            Assert.Equal(DwmCornerMode.Round, WindowOpacityApplier.CornerModeForTests(hwnd));
            Assert.NotNull(WindowOpacityApplier.BorderColorSuppressedForTests(hwnd));
            shell.Close();
        }
        finally
        {
            // Restore the static for the rest of the suite (sharp-dark default = Default).
            ThemeResourceApplier.Apply(new ResourceDictionary(), new ThemeSettings());
        }
    });

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr newValue);

    // --- Strip auto-hide (spec 7.2) ---

    private static PlayerWindow NewTargetPlayer() =>
        new(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540,
            fallbackTarget: new YouTubeTarget { VideoId = "dQw4w9WgXcQ" });

    private static PlayerWindow NewAutoHidePlayer() =>
        new(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540,
            fallbackTarget: new YouTubeTarget { VideoId = "dQw4w9WgXcQ" }, stripAutoHide: true);

    [Fact]
    public void Focused_settings_request_keeps_settings_reachable_from_the_popout() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var requests = 0;
        w.SettingsRequested += (_, _) => requests++;

        w.HandleFocusedActionForTests(PlayerFirstSurfaceProtocol.ActionSettings);
        Assert.Equal(0, requests); // deferred out of WebMessageReceived
        w.Dispatcher.Invoke(static () => { }, DispatcherPriority.Background);

        Assert.Equal(1, requests);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Caption_buttons_follow_maximize_and_restore_without_accumulating_resize_space(bool popout) =>
        StaTestThread.Invoke(() =>
        {
            Window w = popout ? NewPlayer() : new MainWindow(new AppSettings());
            var action = (Button)w.FindName(popout ? "ExpandButton" : "MaximizeButton");
            var buttons = (StackPanel)action.Parent;
            var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(action);
            var content = (FrameworkElement)w.Content;
            var close = (Button)w.FindName("CloseButton");
            // At 450 DIP the Popout can fit the optional buttons only without its resize band.
            double width = popout ? 450 : 1180;

            void Check(bool expanded)
            {
                content.Measure(new Size(width, 760));
                content.Arrange(new Rect(0, 0, width, 760));
                content.UpdateLayout();
                Assert.Equal(expanded ? WindowState.Maximized : WindowState.Normal, w.WindowState);
                var right = expanded ? 0 : BorderlessResizeHitTestPolicy.ResizeBorderDip;
                Assert.Equal(new Thickness(0, 0, right, 0), buttons.Margin);
                // The floating Popout can have a separate accent border outside the strip.
                var strip = (FrameworkElement)buttons.Parent;
                var edge = close.TranslatePoint(new Point(close.ActualWidth, 0), strip).X;
                Assert.InRange(strip.ActualWidth - edge, right - 0.5, right + 0.5);
                if (expanded)
                    Assert.InRange(close.TranslatePoint(new Point(close.ActualWidth, 0), content).X, width - 0.5, width + 0.5);
                if (popout)
                    Assert.Equal(expanded ? Visibility.Visible : Visibility.Collapsed,
                        ((Button)w.FindName("SettingsButton")).Visibility);
                var text = popout ? (expanded ? "Restore popout" : "Expand popout")
                                  : (expanded ? "Restore" : "Maximize");
                Assert.Equal(text, action.ToolTip);
                Assert.Equal(text, peer.GetName());
                if (!popout) Assert.Equal(expanded ? "\uE923" : "\uE922", action.Content);
            }

            try
            {
                Check(false);
                for (int cycle = 0; cycle < 2; cycle++)
                {
                    action.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(true);
                    action.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(false);
                }
            }
            finally { w.Close(); }
        });

    // --- Expand / restore affordance ---

    private static void ClickExpand(PlayerWindow w) =>
        ((Button)w.FindName("ExpandButton")!).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void Expand_button_toggles_maximized_in_normal_mode_and_keeps_the_affordance_honest() =>
        StaTestThread.Invoke(() =>
        {
            // Normal mode deliberately: the native button must serve BOTH presentations.
            var w = NewPlayer();
            Assert.Same(w.FindResource("IconExpand"), w.ExpandIconForTests);
            Assert.Equal("Expand popout", w.ExpandToolTipForTests);

            ClickExpand(w);
            Assert.Equal(WindowState.Maximized, w.WindowState);
            Assert.Same(w.FindResource("IconRestore"), w.ExpandIconForTests);
            Assert.Equal("Restore popout", w.ExpandToolTipForTests);

            ClickExpand(w);
            Assert.Equal(WindowState.Normal, w.WindowState);
            Assert.Same(w.FindResource("IconExpand"), w.ExpandIconForTests);
            Assert.Equal("Expand popout", w.ExpandToolTipForTests);
        });

    [Fact]
    public void Expand_toggle_reveals_a_collapsed_strip_so_restore_stays_reachable() => StaTestThread.Invoke(() =>
    {
        // Any expand path counts as activity, so an
        // auto-hidden strip un-collapses and the restore affordance is reachable in the new state
        // without waiting for the top-edge reveal (Task 4 reversibility).
        var w = NewAutoHidePlayer();
        w.HideControlsForTests();
        w.CompleteHideFadeForTests();
        Assert.True(w.IsChromeStripCollapsedForTests);

        ClickExpand(w);
        Assert.Equal(WindowState.Maximized, w.WindowState);
        Assert.False(w.IsChromeStripCollapsedForTests);
        Assert.True(w.IsChromeStripHitTestVisibleForTests);
    });

    [Fact]
    public void Escape_restores_an_expanded_popout_and_is_inert_otherwise() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Assert.False(w.HandleEscapeForTests());

        ClickExpand(w);
        Assert.True(w.HandleEscapeForTests());
        Assert.Equal(WindowState.Normal, w.WindowState);
        Assert.Same(w.FindResource("IconExpand"), w.ExpandIconForTests);
    });

    [Fact]
    public void Popout_never_launches_expanded_even_from_a_maximized_capture() => StaTestThread.Invoke(() =>
    {
        // Pre-fix settings files can carry Maximized=true; the ctor normalizes it away.
        var w = new PlayerWindow(environment: null!, url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false,
            placement: new PlacementData { X = 20, Y = 20, Width = 900, Height = 560, Maximized = true },
            defaultWidth: 960, defaultHeight: 540);

        Assert.NotNull(w.LaunchPlacementForTests);
        Assert.False(w.LaunchPlacementForTests!.Maximized);
        Assert.Equal(900, w.LaunchPlacementForTests.Width);   // bounds survive the normalization
    });

    // --- In-place retarget + video-aware return state ---

    [Fact]
    public void Non_playable_new_window_targets_are_not_retargeted() => StaTestThread.Invoke(() =>
    {
        var w = NewTargetPlayer();
        var urlBefore = w.CurrentUrlForTests;

        Assert.False(w.TryRetargetForNewWindow("https://www.youtube.com/@SomeChannel"));
        Assert.False(w.TryRetargetForNewWindow("https://example.com/watch?v=dQw4w9WgXcQ"));

        Assert.Equal(urlBefore, w.CurrentUrlForTests);
        Assert.Equal("dQw4w9WgXcQ", w.ReturnVideoId);   // launch state untouched
    });

    // --- Background room tones (docs/Theme_Preset_Differences.md) ---

    [Fact]
    public void Backgrounds_wear_the_accent_room_tones() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        var res = System.Windows.Application.Current.Resources;

        // Letterbox: the placeholder and Normal popout canvas ride the derived tint, not Black.
        var letterbox = Assert.IsType<SolidColorBrush>(res["AccentLetterbox"]);
        Assert.NotEqual(Colors.Black, letterbox.Color);   // default intensity carries a faint tone
        Assert.Same(letterbox, ((Border)w.FindName("SourcePlaceholder")!).Background);
        Assert.Same(letterbox, NewPlayer().Background);

        // Room tone: the main window, toolbar, and source letterbox wear the washed background so the
        // browser stage blends seamlessly into the shell; Settings keeps the flat one.
        var wash = Assert.IsType<SolidColorBrush>(res["AppBackgroundWash"]);
        Assert.Same(wash, w.Background);
        Assert.Null(((Grid)w.FindName("SourceToolbar")!).Background);
        Assert.Same(wash, ((Grid)w.FindName("SourceLetterbox")!).Background);
        Assert.NotEqual((Color)res["AppBackgroundColor"], wash.Color);
    });

    // --- Playlist context in the popout's return identity (spec 22.1: return preserves it) ---

    [Fact]
    public void Popout_source_change_tracks_the_playlist_context() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        w.TrackReturnIdentity("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PL0123456789");

        Assert.Equal("BBBBBBBBBBB", w.ReturnVideoId);
        Assert.Equal("PL0123456789", w.ReturnPlaylistId);
    });

    [Fact]
    public void Popout_source_change_tracks_mix_lists_like_any_playlist() => StaTestThread.Invoke(() =>
    {
        // RD queues advance in the Normal popout; return must follow the mix, not strip it.
        var w = NewPlayer();
        w.TrackReturnIdentity("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=RDdQw4w9WgXcQ");

        Assert.Equal("BBBBBBBBBBB", w.ReturnVideoId);
        Assert.Equal("RDdQw4w9WgXcQ", w.ReturnPlaylistId);
    });

    [Fact]
    public void Popout_source_change_clears_the_playlist_when_the_video_leaves_the_list() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        w.TrackReturnIdentity("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PL0123456789");
        w.TrackReturnIdentity("https://www.youtube.com/watch?v=CCCCCCCCCCC");   // recommendation click

        Assert.Equal("CCCCCCCCCCC", w.ReturnVideoId);
        Assert.Null(w.ReturnPlaylistId);
    });

    [Fact]
    public void Popout_source_change_without_a_video_keeps_the_last_known_identity() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        w.TrackReturnIdentity("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PL0123456789");
        w.TrackReturnIdentity("https://www.youtube.com/feed/library");   // id-hiding page: no evidence of a move

        Assert.Equal("BBBBBBBBBBB", w.ReturnVideoId);
        Assert.Equal("PL0123456789", w.ReturnPlaylistId);
    });

    [Fact]
    public void Popout_launch_seeds_the_playlist_context_from_the_target() => StaTestThread.Invoke(() =>
    {
        var w = new PlayerWindow(environment: null!, url: "https://www.youtube.com/playlist?list=PL0123456789",
            topmost: false, placement: null, defaultWidth: 960, defaultHeight: 540,            fallbackTarget: new YouTubeTarget { PlaylistId = "PL0123456789", IsPlaylistOnly = true });

        Assert.Null(w.ReturnVideoId);
        Assert.Equal("PL0123456789", w.ReturnPlaylistId);
    });

    [Fact]
    public void Retarget_follows_the_new_targets_playlist_context() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        Assert.True(w.TryRetargetForNewWindow("https://www.youtube.com/watch?v=recVideo001&list=PL0123456789"));

        Assert.StartsWith("https://www.youtube.com/watch?v=recVideo001", w.CurrentUrlForTests);
        Assert.Equal("recVideo001", w.ReturnVideoId);
        Assert.Equal("PL0123456789", w.ReturnPlaylistId);
        Assert.Contains("list=PL0123456789", w.CurrentUrlForTests);
    });

    // --- Video-aware return on the SOURCE side ---

    [Fact]
    public void Return_to_a_different_video_navigates_and_arms_the_auto_dedup_key() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: "AAAAAAAAAAA");

        w.ApplyReturnActionAsync(new PlayerReturnState
            {
                VideoId = "BBBBBBBBBBB",
                LastKnownSeconds = 42,
                Paused = true,
                Volume = 0.35,
                Muted = true,
                PlaybackRate = 1.25,
            })
            .GetAwaiter().GetResult();   // Navigate completes synchronously (no core to script)

        // The browser never initializes in the test lane, so the navigation queues — the queued
        // URL IS the assertion: the source heads to the RETURNED video at its timestamp.
        Assert.Equal("https://www.youtube.com/watch?v=BBBBBBBBBBB&t=42s", w.PendingUrlForTests);
        // De-dup key armed before navigating: Auto must not instantly re-pop the returned video.
        Assert.Equal("BBBBBBBBBBB", w.AutoLastHandledVideoIdForTests);
        Assert.NotNull(w.PendingReturnReplayForTests);
        Assert.Equal("BBBBBBBBBBB", w.PendingReturnReplayForTests!.VideoId);
        Assert.Equal(42, w.PendingReturnReplayForTests.LastKnownSeconds);
        Assert.True(w.PendingReturnReplayForTests.Paused);
        Assert.Equal(0.35, w.PendingReturnReplayForTests.Volume);
        Assert.True(w.PendingReturnReplayForTests.Muted);
        Assert.Equal(1.25, w.PendingReturnReplayForTests.PlaybackRate);
    });

    [Fact]
    public void Return_to_a_different_video_without_popout_sample_replays_launch_settings() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(
            sourceVideoId: "AAAAAAAAAAA",
            sourceWasPlayingAtPopout: true,
            sourceVolumeAtPopout: 0.72,
            sourceMutedAtPopout: false,
            sourcePlaybackRateAtPopout: 1.5);

        w.ApplyReturnActionAsync(new PlayerReturnState
            {
                VideoId = "BBBBBBBBBBB",
                LastKnownSeconds = 7,
            })
            .GetAwaiter().GetResult();

        Assert.Equal("https://www.youtube.com/watch?v=BBBBBBBBBBB&t=7s", w.PendingUrlForTests);
        Assert.NotNull(w.PendingReturnReplayForTests);
        Assert.Equal("BBBBBBBBBBB", w.PendingReturnReplayForTests!.VideoId);
        Assert.Equal(7, w.PendingReturnReplayForTests.LastKnownSeconds);
        Assert.False(w.PendingReturnReplayForTests.Paused);
        Assert.Equal(0.72, w.PendingReturnReplayForTests.Volume);
        Assert.False(w.PendingReturnReplayForTests.Muted);
        Assert.Equal(1.5, w.PendingReturnReplayForTests.PlaybackRate);
    });

    [Fact]
    public void Return_on_the_same_video_seeks_rather_than_navigates() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: "AAAAAAAAAAA", sourceWasPlayingAtPopout: true);

        w.ApplyReturnActionAsync(new PlayerReturnState { VideoId = "AAAAAAAAAAA", LastKnownSeconds = 95, Paused = false })
            .GetAwaiter().GetResult();

        Assert.Equal(ReturnAction.SeekAndPlay, w.LastReturnActionForTests);
        Assert.Equal((95, true), w.LastRestoreForTests);
        Assert.Null(w.PendingUrlForTests);               // the seek path scripts a live core instead
        Assert.Equal("AAAAAAAAAAA", w.AutoLastHandledVideoIdForTests);
        Assert.Equal(AutoPopDecision.Skip, AutoPopoutPolicy.Decide(
            autoEnabled: true,
            state: new PlayerState(95, false, 120, 1, false, 1) { VideoId = "AAAAAAAAAAA" },
            isWatchVideo: true,
            currentVideoId: "AAAAAAAAAAA",
            lastHandledVideoId: w.AutoLastHandledVideoIdForTests,
            popoutActive: false));
    });

    [Fact]
    public void Return_to_a_different_video_carries_the_playlist_context() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: "AAAAAAAAAAA");

        w.ApplyReturnActionAsync(new PlayerReturnState
            {
                VideoId = "BBBBBBBBBBB",
                PlaylistId = "PL0123456789",
                LastKnownSeconds = 42,
            })
            .GetAwaiter().GetResult();

        // The queue survives the return: the source lands on the playlist's watch URL, not a bare video.
        Assert.Equal("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PL0123456789&t=42s", w.PendingUrlForTests);
        Assert.NotNull(w.PendingReturnReplayForTests);
        Assert.Equal("PL0123456789", w.PendingReturnReplayForTests!.PlaylistId);
    });

    [Fact]
    public void Return_uses_the_last_position_of_the_matching_video_and_list() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: "AAAAAAAAAAA");
        var state = new PlayerReturnState { LastKnownSeconds = 42 };
        state.TrackTarget(new YouTubeTarget { VideoId = "BBBBBBBBBBB", PlaylistId = "PL123", PlaylistIndex = 4 });
        state.TrackTarget(new YouTubeTarget { VideoId = "BBBBBBBBBBB", PlaylistId = "PL123" });
        w.ApplyReturnActionAsync(state).GetAwaiter().GetResult();

        Assert.Equal("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PL123&index=4&t=42s", w.PendingUrlForTests);
        Assert.Equal(4, w.PendingReturnReplayForTests!.PlaylistIndex);
    });

    [Fact]
    public void Return_on_the_same_video_into_a_new_list_navigates_with_that_list() => StaTestThread.Invoke(() =>
    {
        // Source on a bare video; in the popout the user started a Mix that begins with it. Spec 14:
        // a different list navigates — a seek would keep the Source on the video without the Mix.
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: "AAAAAAAAAAA", sourcePlaylistId: null);

        w.ApplyReturnActionAsync(new PlayerReturnState
            {
                VideoId = "AAAAAAAAAAA",
                PlaylistId = "RDAAAAAAAAAAA",
                LastKnownSeconds = 42,
                Paused = false,
            })
            .GetAwaiter().GetResult();

        Assert.Equal("https://www.youtube.com/watch?v=AAAAAAAAAAA&list=RDAAAAAAAAAAA&t=42s", w.PendingUrlForTests);
        Assert.Equal("AAAAAAAAAAA", w.AutoLastHandledVideoIdForTests);
        Assert.NotNull(w.PendingReturnReplayForTests);
        Assert.Equal("RDAAAAAAAAAAA", w.PendingReturnReplayForTests!.PlaylistId);
        Assert.False(w.PendingReturnReplayForTests.Paused);
    });

    [Fact]
    public void Return_on_the_same_video_and_list_still_seeks() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: "AAAAAAAAAAA", sourcePlaylistId: "PL0123456789");

        w.ApplyReturnActionAsync(new PlayerReturnState
            {
                VideoId = "AAAAAAAAAAA",
                PlaylistId = "PL0123456789",
                LastKnownSeconds = 42,
            })
            .GetAwaiter().GetResult();

        Assert.Null(w.PendingUrlForTests);
        Assert.Null(w.PendingReturnReplayForTests);
    });

    [Fact]
    public void Playlist_only_launch_returns_by_navigating_to_the_reported_video() => StaTestThread.Invoke(() =>
    {
        // Popped out from a playlist PAGE (no source video id, spec 22.1): the popout started the
        // queue, so returning must follow the user to wherever the queue got to.
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: null, popoutLaunchedWithoutVideo: true);

        w.ApplyReturnActionAsync(new PlayerReturnState
            {
                VideoId = "BBBBBBBBBBB",
                PlaylistId = "PL0123456789",
                LastKnownSeconds = 7,
            })
            .GetAwaiter().GetResult();

        Assert.Equal("https://www.youtube.com/watch?v=BBBBBBBBBBB&list=PL0123456789&t=7s", w.PendingUrlForTests);
        Assert.Equal("BBBBBBBBBBB", w.AutoLastHandledVideoIdForTests);   // returned video must not re-pop
    });

    [Fact]
    public void Playlist_only_launch_with_no_reported_video_does_not_navigate() => StaTestThread.Invoke(() =>
    {
        // The popout never left the playlist page: there is nowhere to navigate, the source is
        // already on the very page the user launched from.
        var w = new MainWindow();
        w.SeedPopoutReturnForTests(sourceVideoId: null, popoutLaunchedWithoutVideo: true);

        w.ApplyReturnActionAsync(new PlayerReturnState()).GetAwaiter().GetResult();

        Assert.Null(w.PendingUrlForTests);
    });

    [Fact]
    public void Strip_auto_hide_collapses_after_the_fade_and_activity_restores_it() => StaTestThread.Invoke(() =>
    {
        var w = NewAutoHidePlayer();
        Assert.True(w.StripAutoHideForTests);
        Assert.False(w.IsChromeStripCollapsedForTests);   // visible on construction

        w.HideControlsForTests();
        w.CompleteHideFadeForTests();   // the fade's Completed callback (clocks don't tick headless)
        Assert.True(w.IsChromeStripCollapsedForTests);
        Assert.False(w.IsChromeStripHitTestVisibleForTests);   // Q-8: hidden strip swallows no clicks

        w.OnUserActivityForTests();   // any reveal path must restore the layout row immediately
        Assert.False(w.IsChromeStripCollapsedForTests);
        Assert.True(w.IsChromeStripHitTestVisibleForTests);
    });

    [Fact]
    public void Strip_does_not_collapse_when_auto_hide_is_off() => StaTestThread.Invoke(() =>
    {
        var w = NewTargetPlayer();   // fade on, auto-hide off: the shipped behavior, byte-for-byte
        w.HideControlsForTests();
        w.CompleteHideFadeForTests();

        Assert.False(w.IsChromeStripCollapsedForTests);        // faded, but the row is still reserved
        Assert.False(w.IsChromeStripHitTestVisibleForTests);
    });

    [Fact]
    public void Reveal_mid_fade_keeps_the_strip_interactive_and_uncollapsed() => StaTestThread.Invoke(() =>
    {
        // Activity lands between the hide decision and the fade's completion: the late completion
        // callback must not knock down a strip the user just got back.
        var w = NewAutoHidePlayer();
        w.HideControlsForTests();
        w.OnUserActivityForTests();
        w.CompleteHideFadeForTests();   // the stale callback fires after the reveal

        Assert.False(w.IsChromeStripCollapsedForTests);
        Assert.True(w.IsChromeStripHitTestVisibleForTests);
    });

    [Fact]
    public void Strip_does_not_collapse_while_keyboard_focus_is_inside_it() => StaTestThread.Invoke(() =>
    {
        // Review 2026-11-29 §4 row A4: the auto-hide collapse yanked the strip (and its hit-testing)
        // out from under keyboard focus, so tabbing into the bar made it vanish mid-keystroke. Both
        // the hide decision and the fade completion must respect Keyboard.FocusedElement.
        var w = NewAutoHidePlayer();
        try
        {
            w.Show();
            var pin = Assert.IsType<ToggleButton>(w.FindName("PinToggle"));
            Assert.Same(pin, Keyboard.Focus(pin));   // focus lands inside the strip

            w.HideControlsForTests();
            w.CompleteHideFadeForTests();
            Assert.False(w.IsChromeStripCollapsedForTests);
            Assert.True(w.IsChromeStripHitTestVisibleForTests);

            // Once focus leaves the strip, the ordinary auto-hide behavior resumes. Focus is moved to
            // a neutral element outside the strip (the window itself cannot take focus while
            // inactive in the test session).
            var root = Assert.IsAssignableFrom<Panel>(
                Assert.IsAssignableFrom<System.Windows.Controls.Border>(w.Content).Child);
            var outsider = new Control { Focusable = true, Width = 0, Height = 0 };
            root.Children.Add(outsider);
            Assert.Same(outsider, Keyboard.Focus(outsider));
            w.HideControlsForTests();
            w.CompleteHideFadeForTests();
            Assert.True(w.IsChromeStripCollapsedForTests);
            Assert.False(w.IsChromeStripHitTestVisibleForTests);
        }
        finally
        {
            w.Close();
        }
    });

    [Fact]
    public void Turning_auto_hide_off_restores_a_collapsed_strip() => StaTestThread.Invoke(() =>
    {
        var w = NewAutoHidePlayer();
        w.HideControlsForTests();
        w.CompleteHideFadeForTests();
        Assert.True(w.IsChromeStripCollapsedForTests);   // precondition: collapsed

        // The settings path (MainWindow live re-apply) turns the behavior off mid-collapse.
        w.ApplyAppearance("#00D4FF", 2500, stripAutoHide: false);

        Assert.False(w.StripAutoHideForTests);
        Assert.False(w.IsChromeStripCollapsedForTests);
    });

    [Fact]
    public void Auto_hide_arms_the_activity_probe_and_fade_off_disarms_it() => StaTestThread.Invoke(() =>
    {
        // At 1.0/1.0 opacity defaults the probe used to never run; the auto-hiding strip needs it
        // for the top-edge reveal (WPF sees no mouse over the WebView2 child). Fade off removes
        // the only idleness source, so the probe must stop with it.
        var w = NewAutoHidePlayer();
        _ = new WindowInteropHelper(w).EnsureHandle();   // SourceInitialized applies opacity + probe
        Assert.True(w.IsOpacityHoverPollRunningForTests);

        var fade = (ToggleButton)w.FindName("FadeToggle")!;
        fade.IsChecked = false;
        Assert.False(w.IsOpacityHoverPollRunningForTests);
        Assert.False(w.IsChromeStripCollapsedForTests);   // fade off pins the strip visible

        fade.IsChecked = true;
        Assert.True(w.IsOpacityHoverPollRunningForTests);

        w.Close();
    });

    [Fact]
    public void SettingsWindow_reflects_and_toggles_strip_auto_hide() => StaTestThread.Invoke(() =>
    {
        var on = new SettingsWindow(isBrowserReady: true, stripAutoHideOverride: true);
        Assert.True(on.StripAutoHide);
        Assert.True(((ToggleButton)on.FindName("StripAutoHideToggle")!).IsChecked);

        var w = new SettingsWindow(isBrowserReady: true, stripAutoHideOverride: false);
        Assert.False(w.StripAutoHide);
        var toggle = (ToggleButton)w.FindName("StripAutoHideToggle")!;
        Assert.False(toggle.IsChecked);
        Assert.False(w.AppearanceChanged);   // seeding must not count as a user change

        toggle.IsChecked = true;
        Assert.True(w.StripAutoHide);
        Assert.True(w.AppearanceChanged);
    });

    [Fact]
    public void Focused_presentation_hides_native_chrome_only_after_the_overlay_handshake() =>
        StaTestThread.Invoke(() =>
        {
            var focused = new PlayerWindow(
                environment: null!,
                url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                topmost: false,
                placement: null,
                defaultWidth: 960,
                defaultHeight: 540,
                presentation: PopoutPresentation.Focused);

            Assert.Equal(PopoutPresentation.Focused, focused.AskedViewForTests);
            Assert.Equal(PopoutPresentation.Standard, focused.Presentation);
            Assert.False(focused.IsFocusedSurfaceActiveForTests);
            Assert.False(focused.IsChromeStripCollapsedForTests); // failure-safe until page overlay exists

            focused.ApplyFocusedSurfaceActiveForTests(true);

            Assert.Equal(PopoutPresentation.Focused, focused.Presentation);
            Assert.True(focused.IsFocusedSurfaceActiveForTests);
            Assert.True(focused.IsChromeStripCollapsedForTests);
            Assert.False(focused.IsChromeStripHitTestVisibleForTests);
            focused.OnUserActivityForTests();

            Assert.True(focused.IsChromeStripCollapsedForTests);
            Assert.False(focused.IsChromeStripHitTestVisibleForTests);

            focused.BeginNavigationForTests();
            Assert.False(focused.IsFocusedSurfaceActiveForTests);
            Assert.False(focused.IsChromeStripCollapsedForTests); // every navigation restores recovery chrome

            Assert.Equal(PopoutPresentation.Standard, NewPlayer().AskedViewForTests);
        });

    [Fact]
    public void Surface_drag_handoff_is_single_shot_and_native_loop_owns_drag_lifecycle() =>
        StaTestThread.Invoke(() =>
        {
            var w = new PlayerWindow(
                environment: null!,
                url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                topmost: false,
                placement: null,
                defaultWidth: 960,
                defaultHeight: 540,
                stripAutoHide: true);
            w.HideControlsForTests();
            w.CompleteHideFadeForTests();
            Assert.True(w.IsChromeStripCollapsedForTests);

            Assert.Throws<InvalidOperationException>(() =>
                w.ExecuteSurfaceDragRequestForTests(leftButtonDown: true, () =>
                {
                    // Posting SC_MOVE is only a queued handoff; the native loop has not started yet.
                    Assert.False(w.IsDraggingForTests);
                    throw new InvalidOperationException("native move failed");
                }));

            Assert.False(w.IsDraggingForTests);
            Assert.False(w.IsSurfaceDragQueuedForTests);
            Assert.True(w.IsChromeStripCollapsedForTests);

            w.OnUserActivityForTests();
            Assert.True(w.IsIdleTimerRunningForTests);
            w.HideControlsForTests();
            w.CompleteHideFadeForTests();
            w.HandleNativeMoveSizeStateChangedForTests(active: true);
            Assert.True(w.IsDraggingForTests);
            Assert.False(w.IsIdleTimerRunningForTests);
            Assert.True(w.IsChromeStripCollapsedForTests);

            w.HandleNativeMoveSizeStateChangedForTests(active: false);
            Assert.False(w.IsDraggingForTests);
            Assert.True(w.IsIdleTimerRunningForTests);
            Assert.True(w.IsChromeStripCollapsedForTests);
        });

    [Fact]
    public void Surface_drag_is_inert_when_maximized_or_the_button_is_up() => StaTestThread.Invoke(() =>
    {
        var w = NewPlayer();
        var nativeMoves = 0;

        w.ExecuteSurfaceDragRequestForTests(leftButtonDown: false, () => nativeMoves++);
        w.WindowState = WindowState.Maximized;
        w.ExecuteSurfaceDragRequestForTests(leftButtonDown: true, () => nativeMoves++);

        Assert.Equal(0, nativeMoves);
        Assert.False(w.IsSurfaceDragQueuedForTests);
        Assert.False(w.IsDraggingForTests);
    });

    [Fact]
    public void Native_move_size_messages_drive_player_activity_and_destroy_cleanup() =>
        StaTestThread.Invoke(() =>
        {
            var w = NewPlayer();
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            Assert.True(BorderlessWindowHelper.HasExpandedResizeSubclassForTests(hwnd));

            w.OnUserActivityForTests();
            Assert.True(w.IsIdleTimerRunningForTests);
            _ = SendMessage(hwnd, WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            Assert.True(w.IsDraggingForTests);
            Assert.False(w.IsIdleTimerRunningForTests);

            _ = SendMessage(hwnd, WM_EXITSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            Assert.False(w.IsDraggingForTests);
            Assert.True(w.IsIdleTimerRunningForTests);

            _ = SendMessage(hwnd, WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            Assert.True(w.IsDraggingForTests);
            w.Close();

            Assert.False(w.IsDraggingForTests);
            Assert.False(w.IsIdleTimerRunningForTests);
            Assert.False(BorderlessWindowHelper.HasExpandedResizeSubclassForTests(hwnd));
        });

    [Fact]
    public void Popout_borderless_blending_hides_edge_border_switches_canvas_to_black_and_expands_resize_inset_when_focused_or_strip_collapsed() =>
        StaTestThread.Invoke(() =>
        {
            var w = new PlayerWindow(
                environment: null!,
                url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                topmost: false,
                placement: null,
                defaultWidth: 960,
                defaultHeight: 540,
                stripAutoHide: true,
                presentation: PopoutPresentation.Focused);
            var edge = (Border)w.FindName("PopoutEdgeBorder")!;
            var playerView = (FrameworkElement)w.FindName("Player")!;
            var letterbox = (SolidColorBrush)Application.Current.Resources["AccentLetterbox"];

            var inset = BorderlessResizeHitTestPolicy.ResizeBorderDip;
            var collapsedInset = BorderlessResizeHitTestPolicy.CollapsedResizeInsetDip;
            var threeEdgeMargin = new Thickness(inset, 0, inset, inset);
            var fourEdgeMargin = new Thickness(collapsedInset);

            // Before the Focused overlay handshake completes, the native strip is visible and the 1px edge + letterbox + 3-edge margin apply.
            Assert.Equal(new Thickness(1), edge.BorderThickness);
            Assert.Same(Application.Current.Resources["PopoutAccentEdge"], edge.BorderBrush);
            Assert.Same(letterbox, w.Background);
            Assert.Equal(threeEdgeMargin, playerView.Margin);

            // Once Focused surface is active, PopoutEdgeBorder disappears, canvas becomes pure black, and all 4 edges collapse to the 6 DIP resize rim.
            w.ApplyFocusedSurfaceActiveForTests(true);
            Assert.Equal(new Thickness(0), edge.BorderThickness);
            Assert.Same(Brushes.Black, w.Background);
            Assert.Equal(fourEdgeMargin, playerView.Margin);

            // Returning to Standard recovery chrome restores the 1px edge, AccentLetterbox, and 3-edge margin.
            w.ApplyFocusedSurfaceActiveForTests(false);
            Assert.Equal(new Thickness(1), edge.BorderThickness);
            Assert.Same(letterbox, w.Background);
            Assert.Equal(threeEdgeMargin, playerView.Margin);

            // Collapsing ChromeStrip on idle fade in Standard mode also hides PopoutEdgeBorder, switches canvas to black, and collapses edges to 6 DIP.
            w.HideControlsForTests();
            w.CompleteHideFadeForTests();
            Assert.True(w.IsChromeStripCollapsedForTests);
            Assert.Equal(new Thickness(0), edge.BorderThickness);
            Assert.Same(Brushes.Black, w.Background);
            Assert.Equal(fourEdgeMargin, playerView.Margin);

            // User activity reveals the strip and restores the Standard frame.
            w.OnUserActivityForTests();
            Assert.False(w.IsChromeStripCollapsedForTests);
            Assert.Equal(new Thickness(1), edge.BorderThickness);
            Assert.Same(letterbox, w.Background);
            Assert.Equal(threeEdgeMargin, playerView.Margin);

            // Rounded corner modes suppress the rectangular 1px edge border so it cannot clip at rounded corners.
            w.ApplyCornerAppearance(DwmCornerMode.SmallRound, 6);
            Assert.Equal(new Thickness(0), edge.BorderThickness);
            w.ApplyCornerAppearance(DwmCornerMode.Round, 12);
            Assert.Equal(new Thickness(0), edge.BorderThickness);
            w.ApplyCornerAppearance(DwmCornerMode.Square, 0);
            Assert.Equal(new Thickness(1), edge.BorderThickness);
        });

    [Fact]
    public void PlayerWindow_pointer_leave_timer_uses_fast_hide_delay_and_hides_chrome() => StaTestThread.Invoke(() =>
    {
        var w = new PlayerWindow(
            environment: null!,
            url: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            topmost: false,
            placement: null,
            defaultWidth: 960,
            defaultHeight: 540,
            stripAutoHide: true);

        Assert.Equal(TimeSpan.FromMilliseconds(FadePolicy.PointerLeaveDelayMs), w.PointerLeaveDelayForTests);
        Assert.False(w.IsChromeStripCollapsedForTests);

        w.SchedulePointerLeaveHideForTests();
        Assert.True(w.IsPointerLeaveTimerRunningForTests);

        w.TriggerPointerLeaveTickForTests();
        w.CompleteHideFadeForTests();
        Assert.False(w.IsPointerLeaveTimerRunningForTests);
        Assert.True(w.IsChromeStripCollapsedForTests);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)w.FindName("ChromeStrip")!).Visibility);
    });

    // --- Dark theme is actually wired at runtime (rebuts the stale "renders light" reports) ---

    [Fact]
    public void Dark_theme_styles_are_applied_at_runtime() => StaTestThread.Invoke(() =>
    {
        var w = new MainWindow();

        // The chrome controls use the dark styles (not platform-default light ones).
        Assert.Same(Application.Current.TryFindResource("DarkTextBox"),
            ((TextBox)w.FindName("UrlBox")!).Style);
        Assert.IsType<Style>(Application.Current.TryFindResource("DangerButton"));

        // The app-wide implicit ToolTip style exists and is dark (Background = SurfaceRaised).
        // The style references the THEMED brush via DynamicResource (so a theme change restyles
        // open tooltips), so resolve it through a realized ToolTip rather than casting the
        // Setter.Value (which is now a DynamicResourceExtension, not a brush).
        var toolTipStyle = Application.Current.TryFindResource(typeof(ToolTip)) as Style;
        Assert.NotNull(toolTipStyle);
        var tip = new ToolTip { Style = toolTipStyle };
        var surfaceRaised = (SolidColorBrush)Application.Current.FindResource("SurfaceRaised");
        var bg = Assert.IsType<SolidColorBrush>(tip.Background);
        Assert.Equal(surfaceRaised.Color, bg.Color);

        // Implicit Slider and CheckBox styles resolve to DarkSlider and DarkCheckBox templates.
        var sliderStyle = Application.Current.TryFindResource(typeof(Slider)) as Style;
        Assert.NotNull(sliderStyle);
        var slider = new Slider { Style = sliderStyle, Minimum = 0, Maximum = 100, Value = 50, Width = 160 };
        slider.Measure(new Size(160, 32));
        slider.Arrange(new Rect(0, 0, 160, 32));
        slider.ApplyTemplate();
        Assert.NotNull(slider.Template.FindName("TrackBackground", slider));
        Assert.NotNull(slider.Template.FindName("PART_Track", slider));

        var checkBoxStyle = Application.Current.TryFindResource(typeof(CheckBox)) as Style;
        Assert.NotNull(checkBoxStyle);
        var checkBox = new CheckBox { Style = checkBoxStyle, Content = "Use custom profile color", IsChecked = true };
        checkBox.Measure(new Size(200, 32));
        checkBox.Arrange(new Rect(0, 0, 200, 32));
        checkBox.ApplyTemplate();
        Assert.NotNull(checkBox.Template.FindName("bd", checkBox));
        Assert.NotNull(checkBox.Template.FindName("CheckMark", checkBox));
    });

    // --- DPI characterization: URL text is not clipped to a band at 150% DPI ---

    [Fact]
    public void UrlText_is_not_clipped_to_a_band_at_150pct_dpi() => StaTestThread.Invoke(() =>
    {
        const double dpi = 144; // 150%
        // Measure the host UNCONSTRAINED vertically so the arranged field height is DRIVEN by
        // DarkTextBox.MinHeight = DensityControlHeight — the dense end (30 DIP, below the old hardcoded
        // 32). A fixed-height host masked clipping by re-stretching the field to 32 regardless of the
        // token, so lowering DensityControlHeight rendered an identical 32 px field — the gate was
        // invariant to the value it claimed to police.
        var expectedHeight = (double)Application.Current.Resources["DensityControlHeight"];
        var box = new TextBox
        {
            Text = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            Width = 320,
            Style = (Style)Application.Current.FindResource("DarkTextBox"),
        };
        var host = new Border { Background = Brushes.Black, Child = box, UseLayoutRounding = false };
        using var presentationSource = new HwndSource(new HwndSourceParameters("PiPlay URL text render test")
        {
            Width = 320,
            Height = (int)Math.Ceiling(expectedHeight),
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP without WS_VISIBLE
        }) { RootVisual = host };

        host.Measure(new Size(320, double.PositiveInfinity));   // unconstrained height: MinHeight drives it
        var h = host.DesiredSize.Height;
        host.Arrange(new Rect(0, 0, 320, h));
        host.UpdateLayout();

        // The arranged field height now IS the density token — proving the gate exercises it (not a
        // fixed 32 px box). If a future DensityControlHeight regression shrank the field, the inked-row
        // check below would catch the clipping at this real dense height.
        Assert.Equal(expectedHeight, box.ActualHeight);

        var rtb = new RenderTargetBitmap(
            (int)Math.Ceiling(320 * dpi / 96), (int)Math.Ceiling(h * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(host);

        var inkedRows = CountInkedRows(rtb);
        Assert.True(inkedRows >= 8, $"Only {inkedRows} inked rows — text appears clipped to a band.");
    });

    // Count horizontal scanlines containing a bright (text-ink) pixel. Text is #F3F5F7 on dark.
    private static int CountInkedRows(RenderTargetBitmap rtb)
    {
        var w = rtb.PixelWidth;
        var h = rtb.PixelHeight;
        var stride = w * 4;
        var px = new byte[h * stride];
        rtb.CopyPixels(px, stride, 0);

        var rows = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * stride + x * 4; // Pbgra32: B,G,R,A
                if (px[i] > 80 || px[i + 1] > 80 || px[i + 2] > 80) { rows++; break; }
            }
        }
        return rows;
    }

    private static FrameworkElement? FindVisualChild(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            var nested = FindVisualChild(child, name);
            if (nested is not null) return nested;
        }
        return null;
    }

    private const int WM_NCHITTEST = 0x0084;
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int WM_EXITSIZEMOVE = 0x0232;

    private static IntPtr MakeLParam(int x, int y) =>
        new(unchecked((x & 0xffff) | ((y & 0xffff) << 16)));

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // Layer 3 constructs real windows (never shown). Close any that remain on the shared STA
    // thread after each test so they don't accumulate on Application.Windows for the whole run.
    public void Dispose() => StaTestThread.Invoke(() =>
    {
        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
        {
            try { w.Close(); } catch { /* a never-shown window may resist closing; ignore */ }
        }
    });
}
