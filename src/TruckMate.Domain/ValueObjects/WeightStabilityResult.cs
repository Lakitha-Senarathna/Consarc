namespace TruckMate.Domain.ValueObjects;

public sealed class WeightStabilityResult
{
    public bool IsStable { get; }
    public decimal ToleranceKg { get; }
    public int StableSeconds { get; }

    public WeightStabilityResult(bool isStable, decimal toleranceKg, int stableSeconds)
    {
        if (toleranceKg < 0)
            throw new ArgumentOutOfRangeException(nameof(toleranceKg));

        if (stableSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(stableSeconds));

        IsStable = isStable;
        ToleranceKg = toleranceKg;
        StableSeconds = stableSeconds;
    }
}