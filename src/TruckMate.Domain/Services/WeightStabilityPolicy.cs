namespace TruckMate.Domain.Services;

public sealed class WeightStabilityPolicy : IWeightStabilityPolicy
{
    public bool IsStable(IReadOnlyCollection<decimal> samples, decimal toleranceKg)
    {
        if (samples is null)
            throw new ArgumentNullException(nameof(samples));

        if (samples.Count == 0)
            return false;

        if (toleranceKg < 0)
            throw new ArgumentOutOfRangeException(nameof(toleranceKg));

        var min = samples.Min();
        var max = samples.Max();

        return (max - min) <= toleranceKg;
    }
}