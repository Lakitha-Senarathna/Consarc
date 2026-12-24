namespace TruckMate.Domain.ValueObjects;

public sealed class StabilityRule
{
    public decimal ToleranceKg { get; }
    public int StableSeconds { get; }

    public StabilityRule(decimal toleranceKg, int stableSeconds)
    {
        if (toleranceKg < 0)
            throw new ArgumentOutOfRangeException(nameof(toleranceKg), "Tolerance cannot be negative.");

        if (stableSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(stableSeconds), "Stable seconds must be greater than zero.");

        ToleranceKg = toleranceKg;
        StableSeconds = stableSeconds;
    }
}