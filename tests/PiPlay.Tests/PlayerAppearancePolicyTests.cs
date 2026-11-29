using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class PlayerAppearancePolicyTests
{
    [Theory]
    [InlineData(null, "cyan")]
    [InlineData("", "cyan")]
    [InlineData("cyan", "cyan")]
    [InlineData("VIOLET", "violet")]
    [InlineData(" green ", "green")]
    [InlineData("not-a-color", "cyan")]
    public void NormalizeAccent_returns_allowed_keys_or_default(string? input, string expected)
    {
        Assert.Equal(expected, PlayerAppearancePolicy.NormalizeAccent(input));
    }

    [Theory]
    [InlineData(700, 700)]
    [InlineData(1200, 1200)]
    [InlineData(2200, 2200)]
    [InlineData(1500, 700)]
    [InlineData(2500, 1200)]
    [InlineData(4000, 2200)]
    [InlineData(0, 1200)]
    [InlineData(1234, 1200)]
    public void NormalizeFadeIdleDelayMs_accepts_only_presets(int input, int expected)
    {
        Assert.Equal(expected, PlayerAppearancePolicy.NormalizeFadeIdleDelayMs(input));
    }
}
