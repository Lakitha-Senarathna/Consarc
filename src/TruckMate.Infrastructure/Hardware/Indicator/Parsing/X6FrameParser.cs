using System.Globalization;
using System.Text.RegularExpressions;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Parsers;

public sealed class X6FrameParser : IIndicatorFrameParser
{
    private static readonly Regex FrameRegex = new(
        @"(?<![\d.])(?<sign>[+-])?\s*(?<weight>\d+(?:\.\d+)?)\s*(?<unit>KG|Kg|kg)(?![A-Za-z])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public string Name => "X6 Parser";

    public void Reset()
    {
    }

    public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc)
    {
        var results = new List<IndicatorParseResult>();

        if (string.IsNullOrWhiteSpace(buffer))
            return results;

        var text = buffer;
        var matches = FrameRegex.Matches(text);

        if (matches.Count == 0)
        {
            buffer = text.Length > 500 ? text[^500..] : text;
            return results;
        }

        var lastConsumed = 0;

        foreach (Match match in matches)
        {
            if (!match.Success)
                continue;

            var signToken = match.Groups["sign"].Value;
            var weightToken = match.Groups["weight"].Value;

            if (!decimal.TryParse(
                    weightToken,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out var kg))
            {
                continue;
            }

            if (signToken == "-")
                kg *= -1;

            kg = decimal.Round(kg, 2, MidpointRounding.AwayFromZero);

            results.Add(new IndicatorParseResult
            {
                RawFrame = match.Value.Trim(),
                Weight = kg,
                DisplayWeight = decimal.Truncate(kg) == kg
                    ? kg.ToString("0", CultureInfo.InvariantCulture)
                    : kg.ToString("0.##", CultureInfo.InvariantCulture),
                Unit = "kg",

                // DIMO output has no stable/unstable token.
                // Treat each valid frame as stable.
                DeviceStableFlag = true,

                StatusToken = "DIMO_KG",
                ReceivedAtUtc = receivedAtUtc
            });

            lastConsumed = match.Index + match.Length;
        }

        var tail = lastConsumed < text.Length ? text[lastConsumed..] : string.Empty;
        buffer = TrimBufferTail(tail);

        return results;
    }

    private static string TrimBufferTail(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        value = value.TrimStart('\r', '\n', ' ', '\t');

        return value.Length > 500 ? value[^500..] : value;
    }
}


//using System.Globalization;
//using System.Text.RegularExpressions;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.Hardware.Models;

//namespace TruckMate.Infrastructure.Hardware.Indicator.Parsers;

//public sealed class X6FrameParser : IIndicatorFrameParser
//{
//    private static readonly Regex FrameRegex = new(
//        @"(?<!\d)(?<status>[0-9:])\s+(?<weight>\d{12})(?=[^\d]|$)",
//        RegexOptions.Compiled | RegexOptions.CultureInvariant);

//    public string Name => "X6 Parser";

//    public void Reset()
//    {
//    }

//    public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc)
//    {
//        var results = new List<IndicatorParseResult>();

//        if (string.IsNullOrWhiteSpace(buffer))
//            return results;

//        string text = buffer;
//        var matches = FrameRegex.Matches(text);

//        if (matches.Count == 0)
//        {
//            buffer = text.Length > 2000 ? text[^2000..] : text;
//            return results;
//        }

//        int lastConsumed = 0;

//        foreach (Match match in matches)
//        {
//            if (!match.Success)
//                continue;

//            string status = match.Groups["status"].Value;
//            string weightToken = match.Groups["weight"].Value;

//            if (!long.TryParse(weightToken, out long raw))
//                continue;

//            decimal kg = raw / 1_000_000m;

//            results.Add(new IndicatorParseResult
//            {
//                RawFrame = match.Value,
//                Weight = kg,
//                DisplayWeight = decimal.Truncate(kg) == kg
//                    ? ((int)kg).ToString(CultureInfo.InvariantCulture)
//                    : kg.ToString("0.###", CultureInfo.InvariantCulture),
//                Unit = "kg",
//                DeviceStableFlag = null,
//                StatusToken = status,
//                ReceivedAtUtc = receivedAtUtc
//            });

//            lastConsumed = match.Index + match.Length;
//        }

//        string tail = lastConsumed < text.Length ? text[lastConsumed..] : string.Empty;
//        buffer = TrimLeadingSeparators(tail);

//        return results;
//    }

//    private static string TrimLeadingSeparators(string s)
//    {
//        if (string.IsNullOrEmpty(s))
//            return string.Empty;

//        int i = 0;
//        while (i < s.Length)
//        {
//            char c = s[i];
//            if (char.IsDigit(c) || c == ':')
//                break;
//            i++;
//        }

//        return i > 0 ? s[i..] : s;
//    }
//}
