using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class PopoutPresentationPolicyTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("standard", "standard")]
    [InlineData(" STANDARD ", "standard")]
    [InlineData("focused", "focused")]
    [InlineData("Focused", "focused")]
    [InlineData("overlay", null)]
    [InlineData("cinema", null)]
    public void NormalizeProfilePresentation_maps_to_the_closed_durable_vocabulary(
        string? input, string? expected)
    {
        Assert.Equal(expected, PopoutPresentationPolicy.NormalizeProfilePresentation(input));
    }

    [Theory]
    [InlineData(null, false, PopoutPresentation.Standard)]
    [InlineData(null, true, PopoutPresentation.Focused)]
    [InlineData("standard", true, PopoutPresentation.Standard)]
    [InlineData("focused", false, PopoutPresentation.Focused)]
    [InlineData("unknown", false, PopoutPresentation.Standard)]
    [InlineData("unknown", true, PopoutPresentation.Focused)]
    public void ResolveEffectivePresentation_applies_profile_then_global_precedence_REQ_PROFILE_01(
        string? profilePresentation, bool globalFocused, PopoutPresentation expected)
    {
        Assert.Equal(expected,
            PopoutPresentationPolicy.ResolveEffectivePresentation(profilePresentation, globalFocused));
    }

}
