using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Domain.Entities;

public sealed class WeighTransactionBagDetail : AuditableEntity<long>
{
    public long WeighTransactionId { get; private set; }
    public int? BagId { get; private set; }
    public string? BagCodeSnapshot { get; private set; }
    public string? BagNameSnapshot { get; private set; }
    public int? BagCount { get; private set; }
    public decimal? BagUnitWeightGrams { get; private set; }
    public decimal? BagUnitWeightKilograms { get; private set; }
    public decimal BagDeductionKilograms { get; private set; }
    public decimal ScaleNetWeightKilograms { get; private set; }
    public decimal FinalNetWeightKilograms { get; private set; }
    public decimal NetAfterBagDeductionKilograms { get; private set; }
    public QualityDeductionMode QualityDeductionMode { get; private set; }
    public decimal? QualityDeductionPercentage { get; private set; }
    public decimal? QualityDeductionQuantityKilograms { get; private set; }
    public decimal QualityDeductionKilograms { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    private WeighTransactionBagDetail() { }

    private WeighTransactionBagDetail(
        long weighTransactionId,
        int? bagId,
        string? bagCodeSnapshot,
        string? bagNameSnapshot,
        int? bagCount,
        decimal? bagUnitWeightGrams,
        decimal? bagUnitWeightKilograms,
        decimal bagDeductionKilograms,
        decimal scaleNetWeightKilograms,
        decimal finalNetWeightKilograms,
        DateTime? createdAt)
    {
        if (weighTransactionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(weighTransactionId));

        WeighTransactionId = weighTransactionId;
        BagId = bagId;
        BagCodeSnapshot = NormalizeOptional(bagCodeSnapshot);
        BagNameSnapshot = NormalizeOptional(bagNameSnapshot);
        BagCount = bagCount;
        BagUnitWeightGrams = bagUnitWeightGrams;
        BagUnitWeightKilograms = bagUnitWeightKilograms;
        BagDeductionKilograms = bagDeductionKilograms;
        ScaleNetWeightKilograms = scaleNetWeightKilograms;
        FinalNetWeightKilograms = finalNetWeightKilograms;
        NetAfterBagDeductionKilograms = scaleNetWeightKilograms - bagDeductionKilograms;
        SetCreated(createdAt: createdAt ?? DateTime.Now);
    }

    public static WeighTransactionBagDetail Create(
        long weighTransactionId,
        decimal firstWeightKg,
        decimal secondWeightKg,
        int? bagCount,
        Bag? activeBag,
        DateTime? createdAt = null)
    {
        if (bagCount < 0)
            throw new ArgumentOutOfRangeException(nameof(bagCount), "Bag count cannot be negative.");

        var scaleNetKg = Math.Abs(secondWeightKg - firstWeightKg);
        var count = bagCount.GetValueOrDefault();

        if (count == 0)
            return CreateWithoutDeduction(weighTransactionId, bagCount, scaleNetKg, createdAt);

        if (activeBag is null)
            throw new InvalidOperationException("An active bag is required when bag count is greater than zero.");

        if (!activeBag.IsActive)
            throw new InvalidOperationException("The selected bag must be active.");

        var bagUnitKg = activeBag.UnitWeightGrams / 1000m;
        var deductionKg = count * bagUnitKg;
        var finalNetKg = scaleNetKg - deductionKg;

        if (finalNetKg < 0)
            throw new InvalidOperationException("Final net weight cannot be negative.");

        return new WeighTransactionBagDetail(
            weighTransactionId,
            activeBag.Id,
            activeBag.Code,
            activeBag.Name,
            count,
            activeBag.UnitWeightGrams,
            bagUnitKg,
            deductionKg,
            scaleNetKg,
            finalNetKg,
            createdAt);
    }

    private static WeighTransactionBagDetail CreateWithoutDeduction(
        long weighTransactionId,
        int? bagCount,
        decimal scaleNetKg,
        DateTime? createdAt)
    {
        return new WeighTransactionBagDetail(
            weighTransactionId,
            null,
            null,
            null,
            bagCount,
            null,
            null,
            0m,
            scaleNetKg,
            scaleNetKg,
            createdAt);
    }

    public static WeighTransactionBagDetail CreateFromLines(
        long weighTransactionId,
        decimal firstWeightKg,
        decimal secondWeightKg,
        IReadOnlyCollection<WeighTransactionBagLine> lines,
        QualityDeductionMode qualityMode,
        decimal? qualityPercentage,
        decimal? qualityQuantityKilograms,
        DateTime? createdAt = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
            throw new InvalidOperationException("At least one bag type is required to complete the transaction.");
        if (lines.Any(x => x.WeighTransactionId != weighTransactionId))
            throw new InvalidOperationException("Bag lines must belong to the selected transaction.");
        if (lines.Select(x => x.BagId).Distinct().Count() != lines.Count)
            throw new InvalidOperationException("The same bag type cannot be added twice.");

        var calculation = WeighingDeductionCalculator.Calculate(
            Math.Abs(secondWeightKg - firstWeightKg),
            lines.Select(x => x.DeductionKilograms),
            qualityMode, qualityPercentage, qualityQuantityKilograms);

        var detail = new WeighTransactionBagDetail(
            weighTransactionId,
            null,
            null,
            null,
            lines.Sum(x => x.Count),
            null,
            null,
            calculation.TotalBagDeductionKilograms,
            calculation.ScaleNetKilograms,
            calculation.FinalNetKilograms,
            createdAt);
        detail.QualityDeductionMode = qualityMode;
        detail.QualityDeductionPercentage = qualityPercentage;
        detail.QualityDeductionQuantityKilograms = qualityQuantityKilograms;
        detail.QualityDeductionKilograms = calculation.QualityDeductionKilograms;
        return detail;
    }

    /// <summary>
    /// A completion with NO bag types selected: Bag Deduction = 0 kg. Quality deduction stays optional (None = 0 kg) and, when
    /// chosen, is calculated exactly like the multi-bag path (on the net after bags, which here equals the scale net).
    /// </summary>
    public static WeighTransactionBagDetail CreateWithoutBags(
        long weighTransactionId,
        decimal firstWeightKg,
        decimal secondWeightKg,
        QualityDeductionMode qualityMode,
        decimal? qualityPercentage,
        decimal? qualityQuantityKilograms,
        DateTime? createdAt = null)
    {
        var calculation = WeighingDeductionCalculator.Calculate(
            Math.Abs(secondWeightKg - firstWeightKg),
            Array.Empty<decimal>(),
            qualityMode, qualityPercentage, qualityQuantityKilograms);

        var detail = new WeighTransactionBagDetail(
            weighTransactionId,
            null,
            null,
            null,
            0,
            null,
            null,
            calculation.TotalBagDeductionKilograms,
            calculation.ScaleNetKilograms,
            calculation.FinalNetKilograms,
            createdAt);
        detail.QualityDeductionMode = qualityMode;
        detail.QualityDeductionPercentage = qualityPercentage;
        detail.QualityDeductionQuantityKilograms = qualityQuantityKilograms;
        detail.QualityDeductionKilograms = calculation.QualityDeductionKilograms;
        return detail;
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
