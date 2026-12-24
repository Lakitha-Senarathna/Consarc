using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Parsers;

public sealed class In221RatioTokenFrameParser : IIndicatorFrameParser
{
    private string? _pendingRatio;
    private string? _carryToken;

    public string Name => "IN221 Ratio Token Parser";

    public void Reset()
    {
        _pendingRatio = null;
        _carryToken = null;
    }

    public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc)
    {
        var results = new List<IndicatorParseResult>();

        string text = (_carryToken ?? string.Empty) + buffer;
        _carryToken = null;
        buffer = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
            return results;

        bool endsWithWhitespace = char.IsWhiteSpace(text[^1]);
        string[] tokens = text.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length == 0)
            return results;

        int usableCount = tokens.Length;

        if (!endsWithWhitespace)
        {
            _carryToken = tokens[^1];
            usableCount--;
        }

        for (int i = 0; i < usableCount; i++)
        {
            string cleaned = tokens[i].Trim();

            if (cleaned == ":0") cleaned = "0:0";
            if (cleaned == ":8") cleaned = "0:8";
            if (cleaned.EndsWith(":0", StringComparison.Ordinal)) cleaned = "0:0";
            if (cleaned.EndsWith(":8", StringComparison.Ordinal)) cleaned = "0:8";

            if (_pendingRatio is not null)
            {
                if (int.TryParse(cleaned, out int weight))
                {
                    results.Add(new IndicatorParseResult
                    {
                        RawFrame = $"{_pendingRatio} {cleaned}",
                        Weight = weight,
                        DisplayWeight = weight.ToString(),
                        Unit = "kg",
                        DeviceStableFlag = _pendingRatio == "0:0",
                        StatusToken = _pendingRatio,
                        ReceivedAtUtc = receivedAtUtc
                    });
                }

                _pendingRatio = null;
                if (!int.TryParse(cleaned, out _))
                    i--;
                continue;
            }

            if (cleaned is "0:0" or "0:8")
            {
                _pendingRatio = cleaned;
            }
        }

        buffer = _carryToken ?? string.Empty;
        return results;
    }
}
