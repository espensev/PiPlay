using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

internal static partial class Program
{
    static string Res(string key) => Application.Current.TryFindResource(key) switch { SolidColorBrush b => b.Color.ToString(), Color c => c.ToString(), CornerRadius r => r.TopLeft.ToString(), null => "none", var o => o.ToString()! };
    static string Look() => $"{Res("AppBackground")} {Res("AccentPrimary")} {Res("RadiusPanel")}";
    static async Task Drag(FrameworkElement e, double from, double to)
    {
        Native.POINT At(double f) { var c = e.PointToScreen(new Point(e.ActualWidth * f, e.ActualHeight / 2)); return new Native.POINT { X = (int)c.X, Y = (int)c.Y }; }
        await Mouse(At(from), 0x200, 0, false); await Mouse(At(from), 0x201, 1, true);
        for (var i = 1; i <= 6; i++) await Mouse(At(from + (to - from) * i / 6), 0x200, 1, true);
        await Mouse(At(to), 0x202, 0, false); await Task.Delay(120);
    }
    static double ThumbAt(Slider s) { var t = Child<Thumb>(s)!; return t.TranslatePoint(new Point(t.ActualWidth / 2, 0), s).X / s.ActualWidth; }
    static T? Child<T>(DependencyObject o) where T : DependencyObject { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if ((c as T ?? Child<T>(c)) is { } hit) return hit; } return null; }

    static async Task SettingsScenario()
    {
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        await Task.Delay(800);
        var file = AppPaths.SettingsFile; var stored = File.ReadAllText(file); var before = Look(); Say("     look before: " + before);

        await Click(Named<Button>("SettingsButton")); Check("the gear opens Settings", await Until(() => Dialog() is not null, 5_000)); var d = Dialog(); if (d is null) return;
        T F<T>(string n) where T : class => (T)d!.FindName(n);
        await Task.Delay(400); Say("     focus: " + Focused()); Shot("settings-appearance", d);

        await Click(F<RadioButton>("CornerStyleRoundChip")); Check("Round corners show at once", Look() != before, Look()); var round = Look();
        await Click(F<RadioButton>("ThemeMinimalPreset")); await Task.Delay(250); Check("Minimal shows at once, with its own corners", Look() != round && F<RadioButton>("CornerStyleThemeChip").IsChecked == true, Look()); Shot("settings-minimal", d);
        await Press(Key.Left); await Task.Delay(250);
        Check("Left goes back to Sharp Dark and keeps the round corners", F<RadioButton>("ThemeSharpDarkPreset").IsChecked == true && F<RadioButton>("CornerStyleRoundChip").IsChecked == true && Look() == round, $"{Focused()}; {Look()}");
        await Press(Key.Right); await Press(Key.Right); await Task.Delay(250);
        Check("Right twice reaches Soft Glass", F<RadioButton>("ThemeSoftGlassPreset").IsChecked == true && F<RadioButton>("ThemeSoftGlassPreset").IsKeyboardFocused, Focused()); Shot("settings-softglass", d);
        await Press(Key.Right); await Task.Delay(200); Check("Right again goes round to Sharp Dark, corners still round", F<RadioButton>("ThemeSharpDarkPreset").IsChecked == true && Look() == round, Look());

        var strength = F<Slider>("AccentIntensitySlider"); await Drag(strength, ThumbAt(strength), 0.95);
        Check("the strength slider follows the mouse", strength.Value > 85, $"{strength.Value:0} {F<TextBlock>("AccentIntensityValueText").Text}");

        await Click(F<RadioButton>("StageTabButton")); await Task.Delay(200);
        Check("the Popout tab opens", F<StackPanel>("AdvancedSectionPanel").IsVisible && !F<StackPanel>("AppearanceSectionPanel").IsVisible); Shot("settings-popout", d);
        await Click(F<RadioButton>("FocusedViewCard")); await Task.Delay(150);
        Check("Focused turns off only the top-bar switch", !F<ToggleButton>("StripAutoHideToggle").IsEnabled && F<RadioButton>("FadeDelayLongPreset").IsEnabled); Shot("settings-popout-focused", d);
        await Click(F<RadioButton>("FadeDelayLongPreset")); Check("the hide delay can be set", F<RadioButton>("FadeDelayLongPreset").IsChecked == true);
        var active = F<Slider>("ActiveOpacitySlider"); await Drag(active, ThumbAt(active), 0.4); Check("the opacity slider follows the mouse", active.Value is > 55 and < 85, $"{active.Value:0} {F<TextBlock>("ActiveOpacityValueText").Text}");
        F<RadioButton>("StageTabButton").Focus(); await Press(Key.Right); await Task.Delay(150);
        Check("Right on the tabs opens Privacy, without a Reset button", F<StackPanel>("PrivacySectionPanel").IsVisible && !F<Button>("ResetPresetDefaultsButton").IsVisible, Focused()); Shot("settings-privacy", d);
        await Press(Key.Right); await Task.Delay(150); Check("Right again goes round to Appearance", F<StackPanel>("AppearanceSectionPanel").IsVisible, Focused());

        await Click(F<Button>("CancelButton")); Check("Cancel closes", await Until(() => Dialog() is null, 3_000)); await Task.Delay(300);
        Check("and everything is as before", Look() == before, Look()); Check("nothing was stored", File.ReadAllText(file) == stored);

        await Click(Named<Button>("SettingsButton")); await Until(() => Dialog() is not null, 5_000); d = Dialog()!; await Task.Delay(300);
        Check("it opens again as stored", F<RadioButton>("ThemeSharpDarkPreset").IsChecked == true && F<RadioButton>("CornerStyleThemeChip").IsChecked == true);
        await Click(F<RadioButton>("CornerStyleSquareChip")); await Click(F<RadioButton>("ThemeSoftGlassPreset")); await Click(F<RadioButton>("CornerStyleRoundChip")); await Click(F<Button>("ResetPresetDefaultsButton")); await Task.Delay(200);
        Check("Reset acts on Soft Glass", F<RadioButton>("CornerStyleThemeChip").IsChecked == true, Look());
        await Click(F<RadioButton>("ThemeSharpDarkPreset")); Check("and leaves Sharp Dark's square corners", F<RadioButton>("CornerStyleSquareChip").IsChecked == true);
        await Click(F<RadioButton>("ThemeSoftGlassPreset")); await Task.Delay(200); var shown = Look();
        await Click(F<Button>("DoneButton")); Check("Done closes", await Until(() => Dialog() is null, 3_000)); await Task.Delay(500);
        Check("the main window keeps what the dialog showed", Look() == shown, Look());
        var now = new SettingsService().Load(); Check("and it is stored", now.Theme.ThemeId == "soft-glass", now.Theme.ThemeId); Shot("settings-main-softglass", s_main);
        await Click(Named<Button>("SettingsButton")); await Until(() => Dialog() is not null, 5_000); d = Dialog()!; await Press(Key.Escape);
        Check("Escape closes", await Until(() => Dialog() is null, 3_000)); Check("and keeps the stored look", Look() == shown);

        // The accent at its strongest, for somebody to look at: every bar wears it, and what is on it has to stand out.
        if (await OpenPopout() is not { } p) return;
        foreach (var theme in new[] { "SharpDark", "Minimal", "SoftGlass" })
        {
            await Click(Named<Button>("SettingsButton")); await Until(() => Dialog() is not null, 5_000); d = Dialog()!; await Click(F<RadioButton>($"Theme{theme}Preset")); strength = F<Slider>("AccentIntensitySlider"); await Drag(strength, ThumbAt(strength), 1); Shot($"settings-100-{theme}", d);
            await Click(F<Button>("DoneButton")); await Until(() => Dialog() is null, 3_000); Shot($"settings-100-{theme}-main", s_main);
            p.Activate(); await Task.Delay(200); await ToBar(); Shot($"settings-100-{theme}-popout", (FrameworkElement)p.Content); Check($"{theme}: the Popout's bar at an intensity of 100", BarShown && Settings.Theme.AccentIntensity == 100, $"bar {(BarShown ? "there" : "hidden")}, intensity {Settings.Theme.AccentIntensity}");
        }
    }
}
