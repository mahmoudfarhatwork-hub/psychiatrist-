using System.Globalization;
using Clinic.Desktop;
using Xunit;

namespace Clinic.Tests;

public sealed class LocalizedAmountParserTests
{
    private static readonly CultureInfo ArabicEgypt = CultureInfo.GetCultureInfo("ar-EG");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [Fact]
    public void AcceptsInvariantDecimalPointInArabicEgyptianCulture()
    {
        Assert.True(LocalizedAmountParser.TryParse("125.50", ArabicEgypt, out var amount));
        Assert.Equal(125.50m, amount);
    }

    [Fact]
    public void AcceptsArabicIndicDigitsAndArabicDecimalSeparator()
    {
        Assert.True(LocalizedAmountParser.TryParse("١٢٥٫٥٠", ArabicEgypt, out var amount));
        Assert.Equal(125.50m, amount);
    }

    [Fact]
    public void AcceptsArabicThousandsSeparatorAndInvariantDecimalPoint()
    {
        Assert.True(LocalizedAmountParser.TryParse("١٬٢٥٠٫٥٠", ArabicEgypt, out var amount));
        Assert.Equal(1250.50m, amount);
    }

    [Fact]
    public void RespectsCulturesUsingCommaAsDecimalSeparator()
    {
        Assert.True(LocalizedAmountParser.TryParse("125,50", German, out var amount));
        Assert.Equal(125.50m, amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("125.555")]
    [InlineData("not a number")]
    public void RejectsInvalidAmounts(string input)
    {
        Assert.False(LocalizedAmountParser.TryParse(input, ArabicEgypt, out _));
    }
}
