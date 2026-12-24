using FluentAssertions;
using TruckMate.Application.Hardware.Models;
using TruckMate.Infrastructure.Hardware.Indicator.Parsers;

namespace TruckMate.Infrastructure.Tests.Hardware.Indicator;

/// <summary>
/// Avery ZM510 parser. Existing "...kg" formats must keep working; the unitless line format a client's ZM510 sends over TCP
/// ("S    00", "S    50", "S   500", "S   4820", "S      12340") is additive and must never be scaled.
/// </summary>
public sealed class Zm510FrameParserTests
{
    private static readonly DateTime Now = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);

    private static IReadOnlyList<IndicatorParseResult> ParseOnce(string input, out string remainder)
    {
        var parser = new Zm510FrameParser();
        var buffer = input;
        var results = parser.Parse(ref buffer, Now);
        remainder = buffer;
        return results;
    }

    // ---------------------------------------------------------------- client format, no scaling
    [Theory]
    [InlineData("S    00\r\n", 0)]
    [InlineData("S    50\r\n", 50)]
    [InlineData("S    500\r\n", 500)]
    [InlineData("S   4820\r\n", 4820)]
    [InlineData("S      12340\r\n", 12340)]
    public void ClientFormat_ParsesTheNumberAsKilograms_WithoutScaling(string frame, int expectedKg)
    {
        var results = ParseOnce(frame, out _);

        results.Should().ContainSingle();
        results[0].Weight.Should().Be(expectedKg);
        results[0].DisplayWeight.Should().Be(expectedKg.ToString());
        results[0].Unit.Should().Be("kg");
        results[0].DeviceStableFlag.Should().BeTrue();
        results[0].StatusToken.Should().Be("S");
    }

    [Theory]
    [InlineData("S    50\r")]
    [InlineData("S    50\n")]
    [InlineData("S    50\r\n")]
    public void ClientFormat_AcceptsCrLfAndCrLfTerminators(string frame)
    {
        var results = ParseOnce(frame, out var remainder);

        results.Should().ContainSingle().Which.Weight.Should().Be(50);
        remainder.Should().BeEmpty();
    }

    [Theory]
    [InlineData("S 50\r\n")]
    [InlineData("S         50\r\n")]
    [InlineData("  S\t50  \r\n")]
    [InlineData("s    50\r\n")]
    public void ClientFormat_AcceptsVariableWhitespace(string frame)
    {
        ParseOnce(frame, out _).Should().ContainSingle().Which.Weight.Should().Be(50);
    }

    [Fact]
    public void ClientFormat_MultipleFramesInOnePacket_AreAllReturnedInOrder()
    {
        var results = ParseOnce("S    00\r\nS    50\r\nS   500\r\nS   4820\r\n", out var remainder);

        results.Select(r => r.Weight).Should().Equal(0m, 50m, 500m, 4820m);
        remainder.Should().BeEmpty();
    }

    [Fact]
    public void ClientFormat_MixedTerminatorsInOnePacket_AreAllReturned()
    {
        var results = ParseOnce("S    10\rS    20\nS    30\r\n", out _);

        results.Select(r => r.Weight).Should().Equal(10m, 20m, 30m);
    }

    [Fact]
    public void ClientFormat_FragmentedInput_IsAssembledAcrossReads()
    {
        var parser = new Zm510FrameParser();
        var buffer = string.Empty;
        var all = new List<IndicatorParseResult>();

        foreach (var chunk in new[] { "S   ", "  48", "20", "\r", "\nS    5", "0\r\n" })
        {
            buffer += chunk;
            all.AddRange(parser.Parse(ref buffer, Now));
        }

        all.Select(r => r.Weight).Should().Equal(4820m, 50m);
        buffer.Should().BeEmpty();
    }

    [Fact]
    public void ClientFormat_IncompleteLastLine_IsKeptUntilItsTerminatorArrives()
    {
        var parser = new Zm510FrameParser();
        var buffer = "S    00\r\nS    5";

        var first = parser.Parse(ref buffer, Now);
        first.Should().ContainSingle().Which.Weight.Should().Be(0);
        buffer.Should().Be("S    5");

        buffer += "00\r\n";
        var second = parser.Parse(ref buffer, Now);
        second.Should().ContainSingle().Which.Weight.Should().Be(500);
    }

    [Fact]
    public void ClientFormat_GarbageAndEmptyLines_AreIgnoredSafely()
    {
        var results = ParseOnce("\r\n\r\n###garbage###\r\nS\r\nS abc\r\nS    50\r\n\r\n???\r\n", out var remainder);

        results.Should().ContainSingle().Which.Weight.Should().Be(50);
        remainder.Should().BeEmpty();
    }

    [Theory]
    [InlineData("garbage\r\n")]
    [InlineData("\r\n")]
    [InlineData("\r\n\r\n")]
    [InlineData("XYZ 123\n")]
    public void ClientFormat_OnlyGarbageOrEmpty_YieldsNothingAndDoesNotThrow(string input)
    {
        var parser = new Zm510FrameParser();
        var buffer = input;

        var results = parser.Parse(ref buffer, Now);

        results.Should().BeEmpty();

        // whatever is left (the existing parser keeps a whitespace-only buffer untouched) must not disturb the next frame
        buffer += "S    50\r\n";
        parser.Parse(ref buffer, Now).Should().ContainSingle().Which.Weight.Should().Be(50);
    }

    [Fact]
    public void ClientFormat_ReconnectAfterPartialFrame_DoesNotGlueTheOldFragmentToTheNewFrame()
    {
        var parser = new Zm510FrameParser();
        var buffer = "S    5";                        // connection drops mid-frame
        parser.Parse(ref buffer, Now).Should().BeEmpty();

        // reconnect: the agent resets the parser and its buffer
        parser.Reset();
        buffer = string.Empty;

        buffer += "S    500\r\n";
        var results = parser.Parse(ref buffer, Now);

        results.Should().ContainSingle().Which.Weight.Should().Be(500);   // not 5500
    }

    [Fact]
    public void ClientFormat_ConstantStream_DoesNotGrowTheBuffer()
    {
        var parser = new Zm510FrameParser();
        var buffer = string.Empty;
        var count = 0;

        for (var i = 0; i < 500; i++)
        {
            buffer += "S    00\r\n";
            count += parser.Parse(ref buffer, Now).Count;
        }

        count.Should().Be(500);
        buffer.Length.Should().BeLessThan(64);
    }

    [Fact]
    public void ClientFormat_MotionFrame_IsReportedAsNotStable()
    {
        var results = ParseOnce("M   1250\r\n", out _);

        results.Should().ContainSingle();
        results[0].Weight.Should().Be(1250);
        results[0].DeviceStableFlag.Should().BeFalse();
        results[0].StatusToken.Should().Be("M");
    }

    // ---------------------------------------------------------------- existing formats keep working
    [Theory]
    [InlineData("S 1234.5kg", 1234.5)]
    [InlineData("S    1234.5 kg\r\n", 1234.5)]
    [InlineData("S+00050kg\r\n", 50)]
    [InlineData("S    50kg", 50)]
    [InlineData("S -0012 kg\r\n", -12)]
    public void ExistingKgFormats_StillParse(string frame, double expectedKg)
    {
        var results = ParseOnce(frame, out _);

        results.Should().ContainSingle();
        results[0].Weight.Should().Be((decimal)expectedKg);
        results[0].Unit.Should().Be("kg");
    }

    [Fact]
    public void ExistingKgFormat_MotionFrame_StillReportsNotStable()
    {
        var results = ParseOnce("M   250.0 kg\r\n", out _);

        results.Should().ContainSingle();
        results[0].DeviceStableFlag.Should().BeFalse();
        results[0].Weight.Should().Be(250m);
    }

    [Fact]
    public void ExistingKgFormat_FragmentedAcrossReads_StillAssembles()
    {
        var parser = new Zm510FrameParser();
        var buffer = "S 12";

        parser.Parse(ref buffer, Now).Should().BeEmpty();
        buffer += "34.5 kg\r\n";

        parser.Parse(ref buffer, Now).Should().ContainSingle().Which.Weight.Should().Be(1234.5m);
    }

    [Fact]
    public void ExistingKgFormat_WithoutTerminator_IsNotHeldBackByTheLineLogic()
    {
        // a legacy frame with no CR/LF at all must still be parsed immediately
        ParseOnce("S    4820 kg", out _).Should().ContainSingle().Which.Weight.Should().Be(4820m);
    }

    [Fact]
    public void ExistingKgFormat_MultipleFramesInOneRead_StillAllParse()
    {
        var results = ParseOnce("S 10.0 kg\r\nS 20.5 kg\r\n", out _);

        results.Select(r => r.Weight).Should().Equal(10.0m, 20.5m);
    }

    [Fact]
    public void ExistingBehaviour_PartialUnterminatedGarbage_IsKeptAsTail()
    {
        var results = ParseOnce("S    ", out var remainder);

        results.Should().BeEmpty();
        remainder.Should().NotBeEmpty();
    }
}
