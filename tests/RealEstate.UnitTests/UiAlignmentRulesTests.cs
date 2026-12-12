using RealEstate.desktop.Styling;
using Xunit;

namespace RealEstate.UnitTests;

public class UiAlignmentRulesTests
{
    [Fact]
    public void AlignmentRuleMappings_EnforceLeftForTextAndRightForNumeric()
    {
        Assert.Equal(UiHorizontalAlignment.Left, UiAlignmentRules.GetHorizontalAlignment(UiValueKind.Text));
        Assert.False(UiAlignmentRules.IsRightAligned(UiValueKind.Text));

        Assert.Equal(UiHorizontalAlignment.Right, UiAlignmentRules.GetHorizontalAlignment(UiValueKind.Numeric));
        Assert.True(UiAlignmentRules.IsRightAligned(UiValueKind.Numeric));
    }

    [Fact]
    public void FromIsNumeric_MapsBooleanFlagAccurately()
    {
        Assert.Equal(UiValueKind.Text, UiAlignmentRules.FromIsNumeric(false));
        Assert.Equal(UiValueKind.Numeric, UiAlignmentRules.FromIsNumeric(true));
    }

    [Theory]
    [InlineData("₱1,500,000.00", true)]
    [InlineData("₱0.00", true)]
    [InlineData("₱1,000,000 – ₱5,000,000", true)]
    [InlineData("5%", true)]
    [InlineData("12.345%", true)]
    [InlineData("42", true)]
    [InlineData("1,250", true)]
    [InlineData("—", true)]
    [InlineData("-", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("Not configured", false)]
    [InlineData("Unavailable", false)]
    [InlineData("Checking", false)]
    [InlineData("Maria Santos", false)]
    [InlineData("Pending Review", false)]
    [InlineData("Nov 30, 2026", false)]
    public void IsFormattedNumericOrPlaceholder_DistinguishesNumericFromTextStrings(string? value, bool expectedNumeric)
    {
        Assert.Equal(expectedNumeric, UiAlignmentRules.IsFormattedNumericOrPlaceholder(value));
    }
}
