using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Parsers;

public sealed class In221HeaderWeightTokenFrameParser : IIndicatorFrameParser
{
    private bool _waitingForWeight;

    public string Name => "IN221 Header Weight Token Parser";

    public void Reset()
    {
        _waitingForWeight = false;
    }

    public IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc)
    {
        var results = new List<IndicatorParseResult>();

        if (string.IsNullOrWhiteSpace(buffer))
            return results;

        string text = buffer;
        string[] tokens = text.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length == 0)
            return results;

        bool endsWithWhitespace = char.IsWhiteSpace(text[^1]);
        int usableCount = tokens.Length;
        string? carryToken = null;

        if (!endsWithWhitespace)
        {
            carryToken = tokens[^1];
            usableCount--;
        }

        for (int i = 0; i < usableCount; i++)
        {
            string token = tokens[i];

            if (_waitingForWeight)
            {
                if (int.TryParse(token, out int w))
                {
                    results.Add(new IndicatorParseResult
                    {
                        RawFrame = token,
                        Weight = w,
                        DisplayWeight = w.ToString(),
                        Unit = "kg",
                        DeviceStableFlag = null,
                        StatusToken = null,
                        ReceivedAtUtc = receivedAtUtc
                    });
                }

                _waitingForWeight = false;
                if (!int.TryParse(token, out _))
                    i--;
                continue;
            }

            if (token.EndsWith(")0", StringComparison.Ordinal))
            {
                if (i + 1 < usableCount)
                {
                    if (int.TryParse(tokens[i + 1], out int w))
                    {
                        results.Add(new IndicatorParseResult
                        {
                            RawFrame = $"{token} {tokens[i + 1]}",
                            Weight = w,
                            DisplayWeight = w.ToString(),
                            Unit = "kg",
                            DeviceStableFlag = null,
                            StatusToken = token,
                            ReceivedAtUtc = receivedAtUtc
                        });
                    }

                    i++;
                }
                else
                {
                    _waitingForWeight = true;
                }
            }
        }

        buffer = carryToken ?? string.Empty;
        return results;
    }
}
