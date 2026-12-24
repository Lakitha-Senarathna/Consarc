using FluentAssertions;
using TruckMate.Application.Anpr;

namespace TruckMate.Application.Tests.Anpr;

public sealed class AnprPlateNormalizerTests
{
    [Theory]
    [InlineData("ABC1234", "ABC1234")]
    [InlineData("  wp-1234  ", "WP-1234")]
    [InlineData("WP CAB-1234", "WP CAB-1234")]
    [InlineData("wp   cab - 1234", "WP CAB - 1234")]
    [InlineData("62-1234", "62-1234")]
    public void ValidPlates_AreTrimmedAndUpperCased_ButKeepHyphensAndSpaces(string raw, string expected)
    {
        AnprPlateNormalizer.TryNormalize(raw, out var plate).Should().BeTrue();
        plate.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("UNKNOWN")]
    [InlineData("None")]
    [InlineData("null")]
    [InlineData("N/A")]
    [InlineData("no plate")]
    [InlineData("---")]
    [InlineData("AB")]                       // too short to be a registration
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")]    // 21 characters
    [InlineData("AB<script>")]               // markup is never a plate
    [InlineData("AB\u0007CD12")]             // control character
    public void PlaceholdersAndGarbage_AreRejected(string? raw)
    {
        AnprPlateNormalizer.TryNormalize(raw, out var plate).Should().BeFalse();
        plate.Should().BeEmpty();
    }

    [Fact]
    public void NormalizeForComparison_MatchesNormalizedPlate()
    {
        AnprPlateNormalizer.NormalizeForComparison("  wp-1234 ").Should().Be("WP-1234");
        AnprPlateNormalizer.NormalizeForComparison(null).Should().BeEmpty();
    }
}
