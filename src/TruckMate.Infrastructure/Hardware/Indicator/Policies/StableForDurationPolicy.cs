using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator.Policies;

public sealed class StableForDurationPolicy : IIndicatorStabilityPolicy
{
    private readonly TimeSpan _requiredDuration;
    private DateTime? _stableSinceUtc;

    public StableForDurationPolicy(TimeSpan requiredDuration)
    {
        _requiredDuration = requiredDuration;
    }

    public IndicatorStableEvaluation Evaluate(IndicatorParseResult parseResult, DateTime receivedAtUtc)
    {
        var deviceStable = parseResult.DeviceStableFlag ?? false;

        if (!deviceStable)
        {
            _stableSinceUtc = null;

            return new IndicatorStableEvaluation
            {
                DeviceStableFlag = false,
                IsStable = false
            };
        }

        _stableSinceUtc ??= receivedAtUtc;

        return new IndicatorStableEvaluation
        {
            DeviceStableFlag = true,
            IsStable = (receivedAtUtc - _stableSinceUtc.Value) >= _requiredDuration
        };
    }

    public void Reset()
    {
        _stableSinceUtc = null;
    }
}