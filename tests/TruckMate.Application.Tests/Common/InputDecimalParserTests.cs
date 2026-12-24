using System.Globalization;
using FluentAssertions;
using TruckMate.Application.Common;

namespace TruckMate.Application.Tests.Common;

public sealed class InputDecimalParserTests
{
    [Theory]
    [InlineData("2.5", "2.5")]
    [InlineData("2,5", "2.5")]
    [InlineData("25", "25")]
    [InlineData("0.1", "0.1")]
    [InlineData("0,1", "0.1")]
    [InlineData(".5", "0.5")]
    [InlineData(",5", "0.5")]
    [InlineData("  2.5  ", "2.5")]
    [InlineData("0.125", "0.125")]
    [InlineData("2,25", "2.25")]
    [InlineData("100", "100")]
    [InlineData("250.5", "250.5")]
    public void TryParse_AcceptsOneDecimalSeparator_DotOrComma(string text, string expected)
    {
        InputDecimalParser.TryParse(text, out var value, out var error).Should().BeTrue(error);

        value.Should().Be(decimal.Parse(expected, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("si-LK")]
    public void TryParse_NeverDependsOnTheCurrentCulture_And_TwoCommaFiveIsNeverTwentyFive(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);

            InputDecimalParser.TryParse("2,5", out var comma).Should().BeTrue();
            InputDecimalParser.TryParse("2.5", out var dot).Should().BeTrue();

            comma.Should().Be(2.5m);
            dot.Should().Be(2.5m);
            comma.Should().NotBe(25m);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("1,234.5")]
    [InlineData("1.234,5")]
    [InlineData("1,234,567")]
    [InlineData("1.234.5")]
    [InlineData("1,2,3")]
    [InlineData("2..5")]
    [InlineData("2,,5")]
    [InlineData("2.5.")]
    public void TryParse_RejectsMultipleOrMixedSeparators(string text)
    {
        InputDecimalParser.TryParse(text, out _, out var error).Should().BeFalse();

        error.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("2,500")]
    [InlineData("1,234")]
    [InlineData("12,345")]
    public void TryParse_RejectsAmbiguousCommaFollowedByExactlyThreeDigits(string text)
    {
        InputDecimalParser.TryParse(text, out _, out var error).Should().BeFalse();

        error.Should().Contain("ambiguous");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("2.5kg")]
    [InlineData("2 5")]
    [InlineData("-2.5")]
    [InlineData("+2.5")]
    [InlineData("1e3")]
    [InlineData(".")]
    [InlineData(",")]
    [InlineData("5.")]
    [InlineData("٢٫٥")]
    public void TryParse_RejectsEmptyMalformedSignedOrNonAsciiInput(string? text)
    {
        InputDecimalParser.TryParse(text, out var value, out var error).Should().BeFalse();

        value.Should().Be(0m);
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void TryParse_DotWithThreeDecimals_IsUnambiguousAndAccepted()
    {
        InputDecimalParser.TryParse("2.500", out var value).Should().BeTrue();

        value.Should().Be(2.5m);
    }

    [Fact]
    public void TryParse_PreservesDecimalPrecisionWithoutFloatingPointError()
    {
        InputDecimalParser.TryParse("0.1", out var value).Should().BeTrue();

        (value + 0.2m).Should().Be(0.3m);
    }

    [Fact]
    public void TryParse_ExtremelyLongDigitStrings_AreRejectedInsteadOfThrowing()
    {
        var text = new string('9', 40);

        InputDecimalParser.TryParse(text, out _, out var error).Should().BeFalse();

        error.Should().NotBeNullOrWhiteSpace();
    }
}
