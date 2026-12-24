using TruckMate.Application.Hardware.Models;

namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorStabilityPolicy
{
    IndicatorStableEvaluation Evaluate(IndicatorParseResult parseResult, DateTime receivedAtUtc);
    void Reset();
}