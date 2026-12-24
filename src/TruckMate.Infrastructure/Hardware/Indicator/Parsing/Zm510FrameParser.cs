using System.Globalization;
using System.Text.RegularExpressions;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Parsers;

public sealed class Zm510FrameParser : IIndicatorFrameParser
{
    private static readonly Regex FrameRegex = new(
        @"(?<state>[SM])\s*(?<weight>[+-]?\d+(?:\.\d+)?)\s*kg",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Additive format seen on a client's ZM510 over TCP: one frame per line, no unit and no scaling, e.g.
    //   "S    00", "S    50", "S   500", "S  4820", "S      12340"   (the number is the weight in kg as printed).
    // It is only tried when the legacy "...kg" format found nothing, so every existing format behaves exactly as before.
    private static readonly Regex LineFrameRegex = new(
        @"^\s*(?<state>[SM])\s*(?<weight>[+-]?\d+(?:\.\d+)?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly char[] LineTerminators = { '\r', '\n' };

    public string Name => "ZM510/E1205 Parser";

    public void Reset()
    {
    }

    public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc)
    {
        var results = new List<IndicatorParseResult>();

        if (string.IsNullOrWhiteSpace(buffer))
            return results;

        string cleaned = CleanIncoming(buffer);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            buffer = string.Empty;
            return results;
        }

        var matches = FrameRegex.Matches(cleaned);
        if (matches.Count == 0)
        {
            // No legacy "...kg" frame: try the line-based unitless format on the raw buffer (CR / LF / CRLF terminated).
            if (TryParseLineFrames(ref buffer, receivedAtUtc, results))
                return results;

            buffer = GetTail(cleaned, 64);
            return results;
        }

        int lastConsumed = 0;

        foreach (Match match in matches)
        {
            if (!match.Success)
                continue;

            var state = match.Groups["state"].Value.ToUpperInvariant();
            var weightToken = match.Groups["weight"].Value;

            if (!decimal.TryParse(weightToken, NumberStyles.Any, CultureInfo.InvariantCulture, out var weight))
                continue;

            results.Add(new IndicatorParseResult
            {
                RawFrame = match.Value,
                Weight = weight,
                DisplayWeight = NormalizeWeight(weight),
                Unit = "kg",
                DeviceStableFlag = state == "S",
                StatusToken = state,
                ReceivedAtUtc = receivedAtUtc
            });

            lastConsumed = match.Index + match.Length;
        }

        var remainder = lastConsumed < cleaned.Length ? cleaned[lastConsumed..] : string.Empty;
        buffer = GetTail(remainder, 64);

        return results;
    }

    /// <summary>
    /// Parses every COMPLETE line (terminated by CR, LF or CRLF) of the raw buffer. An incomplete last line is kept in the
    /// buffer for the next TCP read; empty and malformed lines are ignored. Returns false when the buffer holds no
    /// terminator yet (nothing to decide), so the caller keeps its existing partial-frame handling.
    /// </summary>
    private static bool TryParseLineFrames(ref string buffer, DateTime receivedAtUtc, List<IndicatorParseResult> results)
    {
        var lastTerminator = buffer.LastIndexOfAny(LineTerminators);
        if (lastTerminator < 0)
            return false;

        var completeLines = buffer[..lastTerminator].Split(LineTerminators);
        var remainder = buffer[(lastTerminator + 1)..];

        foreach (var rawLine in completeLines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            var match = LineFrameRegex.Match(line);
            if (!match.Success)
                continue;

            if (!decimal.TryParse(match.Groups["weight"].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var weight))
                continue;

            var state = match.Groups["state"].Value.ToUpperInvariant();
            results.Add(new IndicatorParseResult
            {
                RawFrame = line,
                Weight = weight,
                DisplayWeight = NormalizeWeight(weight),
                Unit = "kg",
                DeviceStableFlag = state == "S",
                StatusToken = state,
                ReceivedAtUtc = receivedAtUtc
            });
        }

        buffer = GetTail(remainder, 64);
        return true;
    }

    private static string CleanIncoming(string input)
    {
        var chars = input
            .Select(c => char.IsControl(c) ? ' ' : c)
            .ToArray();

        return new string(chars);
    }

    private static string NormalizeWeight(decimal weight)
    {
        return decimal.Truncate(weight) == weight
            ? ((int)weight).ToString(CultureInfo.InvariantCulture)
            : weight.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string GetTail(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return text.Length <= maxLen ? text : text[^maxLen..];
    }
}
