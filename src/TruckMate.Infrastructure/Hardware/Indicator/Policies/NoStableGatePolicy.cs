using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Policies;

public sealed class NoStableGatePolicy : IIndicatorStabilityPolicy
{
    public IndicatorStableEvaluation Evaluate(IndicatorParseResult parseResult, DateTime receivedAtUtc)
    {
        var deviceStable = parseResult.DeviceStableFlag ?? true;

        return new IndicatorStableEvaluation
        {
            DeviceStableFlag = deviceStable,
            IsStable = true
        };
    }

    public void Reset()
    {
    }
}