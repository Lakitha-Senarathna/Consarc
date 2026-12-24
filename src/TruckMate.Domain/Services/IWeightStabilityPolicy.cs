namespace TruckMate.Domain.Services;

public interface IWeightStabilityPolicy
{
    bool IsStable(IReadOnlyCollection<decimal> samples, decimal toleranceKg);
}