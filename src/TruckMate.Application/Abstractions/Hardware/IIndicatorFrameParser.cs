using TruckMate.Application.Hardware.Models;

namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorFrameParser
{
    string Name { get; }

    IReadOnlyList<IndicatorParseResult> Parse(ref string buffer, DateTime receivedAtUtc);
    void Reset();
}
