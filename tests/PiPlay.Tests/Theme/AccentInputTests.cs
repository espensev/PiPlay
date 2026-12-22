using System.Windows.Media;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class AccentInputTests
{
    [Theory]
    [InlineData("#2DB57F", "#2DB57F")]
    [InlineData("  2db57f ", "#2DB57F")]
    [InlineData("787878", "#787878")]
    public void Six_hex_digits_are_a_color(string text, string color) =>
        Assert.Equal((color, null), AccentInput.ReadHex(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#2D")]
    [InlineData("#F80")]        // three digits are on the way to six
    [InlineData("2DB57")]
    public void A_hex_color_on_its_way_is_no_mistake(string? text) =>
        Assert.Equal((null, null), AccentInput.ReadHex(text));

    [Theory]
    [InlineData("#2DG", "“G” is not a hex digit. Use 0 to 9 and A to F.")]
    [InlineData("not-a-color", "“n” is not a hex digit. Use 0 to 9 and A to F.")]
    [InlineData("#2D\U0001F3A8", "“\U0001F3A8” is not a hex digit. Use 0 to 9 and A to F.")]
    [InlineData("#2DB57F1", "A hex color has six digits.")]
    public void A_hex_mistake_is_named(string text, string problem) =>
        Assert.Equal((null, problem), AccentInput.ReadHex(text));

    [Theory]
    [InlineData("0", 0)]
    [InlineData("007", 7)]
    [InlineData(" 255 ", 255)]
    public void A_channel_is_a_number_up_to_255(string text, int value) =>
        Assert.Equal(((byte?)value, null), AccentInput.ReadChannel(text, "Red"));

    [Theory]
    [InlineData("", null)]      // on its way
    [InlineData("256", "Red goes from 0 to 255.")]
    [InlineData("99999999999", "Red goes from 0 to 255.")]
    [InlineData("-1", "Red takes digits only.")]
    [InlineData("1e2", "Red takes digits only.")]
    public void A_channel_mistake_is_named(string text, string? problem) =>
        Assert.Equal((null, problem), AccentInput.ReadChannel(text, "Red"));

    /// <summary>What the note says is what the theme paints: the same rule on the same surface.</summary>
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_painted_color_is_the_one_the_theme_uses(string themeId)
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        var surface = ThemeColors.ParseColor(preset.Palette.SurfaceHover);
        foreach (var color in new[] { "#000000", "#202060", "#8B0000", "#0000FF", "#787878", "#FFFFFF" })
        {
            var painted = AccentInput.Hex(ThemeColors.DeriveAccentSet(color, preset).Primary);
            Assert.Equal(painted == color ? null : painted, AccentInput.PaintedInstead(color, surface));
        }
        Assert.NotNull(AccentInput.PaintedInstead("#202060", surface));
        // Nobody should read about a correction to a color PiPlay offers.
        Assert.All(ThemeCatalog.AccentOptions, o => Assert.Null(AccentInput.PaintedInstead(o.HexColor, surface)));
    }
}
