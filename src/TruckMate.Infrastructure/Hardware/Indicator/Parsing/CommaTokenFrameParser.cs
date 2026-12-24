using System.Globalization;
using System.Text.RegularExpressions;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Parsers;

public sealed class CommaTokenFrameParser : IIndicatorFrameParser
{
    private static readonly Regex LineRegex = new(
        @"(?<state>ST|US)\s*,\s*(?<mode>[A-Z]{2})\s*,\s*(?<sign>[+-])\s*(?<weight>\d+(?:\.\d+)?)\s*kg",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string Name => "Comma Token Parser";

    public void Reset()
    {
    }

    public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc)
    {
        var results = new List<IndicatorParseResult>();

        if (string.IsNullOrWhiteSpace(buffer))
            return results;

        string text = buffer;
        var matches = LineRegex.Matches(text);

        if (matches.Count == 0)
        {
            buffer = GetTail(text, 128);
            return results;
        }

        int lastConsumed = 0;

        foreach (Match match in matches)
        {
            if (!match.Success)
                continue;

            string state = match.Groups["state"].Value.ToUpperInvariant();
            string mode = match.Groups["mode"].Value.ToUpperInvariant();
            string sign = match.Groups["sign"].Value;
            string weightText = match.Groups["weight"].Value;

            if (!decimal.TryParse(weightText, NumberStyles.Any, CultureInfo.InvariantCulture, out var weight))
                continue;

            if (sign == "-")
                weight *= -1;

            results.Add(new IndicatorParseResult
            {
                RawFrame = match.Value,
                Weight = weight,
                DisplayWeight = weight.ToString(CultureInfo.InvariantCulture),
                Unit = "kg",
                DeviceStableFlag = state == "ST",
                StatusToken = state,
                SecondaryToken = mode,
                ReceivedAtUtc = receivedAtUtc
            });

            lastConsumed = match.Index + match.Length;
        }

        var remainder = lastConsumed < text.Length ? text[lastConsumed..] : string.Empty;
        buffer = GetTail(remainder, 128);

        return results;
    }

    private static string GetTail(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return text.Length <= maxLen ? text : text[^maxLen..];
    }
}
