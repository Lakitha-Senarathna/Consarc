using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Services;

public static class WeighingDeductionCalculator
{
    public static WeighingDeductionResult Calculate(
        decimal scaleNetKilograms,
        IEnumerable<decimal> bagLineDeductions,
        QualityDeductionMode mode,
        decimal? percentage,
        decimal? quantityKilograms)
    {
        ArgumentNullException.ThrowIfNull(bagLineDeductions);
        if (scaleNetKilograms < 0m)
            throw new ArgumentOutOfRangeException(nameof(scaleNetKilograms));

        var deductions = bagLineDeductions.ToArray();
        if (deductions.Any(x => x < 0m))
            throw new ArgumentOutOfRangeException(nameof(bagLineDeductions), "Bag line deduction cannot be negative.");
        var bagDeduction = decimal.Round(deductions.Sum(), 6, MidpointRounding.AwayFromZero);
        if (bagDeduction < 0m || bagDeduction > scaleNetKilograms)
            throw new InvalidOperationException("Bag deduction cannot exceed scale net weight.");

        var afterBags = scaleNetKilograms - bagDeduction;
        decimal qualityDeduction;
        switch (mode)
        {
            case QualityDeductionMode.None:
                if (percentage.HasValue || quantityKilograms.HasValue)
                    throw new ArgumentException("Quality values must be empty when no quality deduction is selected.");
                qualityDeduction = 0m;
                break;
            case QualityDeductionMode.Percentage:
                if (!percentage.HasValue || percentage.Value <= 0m || percentage.Value > 100m || quantityKilograms.HasValue ||
                    decimal.Round(percentage.Value, 4) != percentage.Value)
                    throw new ArgumentException("Quality percentage must be greater than zero, at most 100, and use at most four decimal places.");
                qualityDeduction = decimal.Round(afterBags * percentage.Value / 100m, 6, MidpointRounding.AwayFromZero);
                break;
            case QualityDeductionMode.QuantityKilograms:
                if (!quantityKilograms.HasValue || quantityKilograms.Value <= 0m || percentage.HasValue ||
                    decimal.Round(quantityKilograms.Value, 6) != quantityKilograms.Value)
                    throw new ArgumentException("Quality deduction quantity must be greater than zero and use at most six decimal places.");
                qualityDeduction = quantityKilograms.Value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (qualityDeduction > afterBags)
            throw new InvalidOperationException("Quality deduction cannot exceed net weight after bags.");

        return new WeighingDeductionResult(scaleNetKilograms, bagDeduction, afterBags,
            qualityDeduction, afterBags - qualityDeduction);
    }
}

public sealed record WeighingDeductionResult(
    decimal ScaleNetKilograms,
    decimal TotalBagDeductionKilograms,
    decimal NetAfterBagDeductionKilograms,
    decimal QualityDeductionKilograms,
    decimal FinalNetKilograms);
