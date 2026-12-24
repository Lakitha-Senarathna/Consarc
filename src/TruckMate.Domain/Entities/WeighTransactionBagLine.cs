using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class WeighTransactionBagLine : AuditableEntity<long>
{
    public long WeighTransactionId { get; private set; }
    public int BagId { get; private set; }
    public string BagCodeSnapshot { get; private set; } = string.Empty;
    public string BagNameSnapshot { get; private set; } = string.Empty;
    public int Count { get; private set; }
    public decimal BagUnitWeightGrams { get; private set; }
    public decimal BagUnitWeightKilograms { get; private set; }
    public decimal DeductionKilograms { get; private set; }
    public bool IsFirstWeightLine { get; private set; }

    private WeighTransactionBagLine() { }

    public static WeighTransactionBagLine Create(
        long transactionId,
        Bag bag,
        int count,
        bool isFirstWeightLine,
        DateTime? createdAt = null)
    {
        if (transactionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(transactionId));
        ArgumentNullException.ThrowIfNull(bag);
        if (bag.Id <= 0 || !bag.IsActive)
            throw new InvalidOperationException("The selected bag type must be active.");
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Bag line count must be greater than zero.");

        var unitKg = bag.UnitWeightGrams / 1000m;
        var line = new WeighTransactionBagLine
        {
            WeighTransactionId = transactionId,
            BagId = bag.Id,
            BagCodeSnapshot = bag.Code,
            BagNameSnapshot = bag.Name,
            Count = count,
            BagUnitWeightGrams = bag.UnitWeightGrams,
            BagUnitWeightKilograms = unitKg,
            DeductionKilograms = count * unitKg,
            IsFirstWeightLine = isFirstWeightLine
        };
        line.SetCreated(createdAt: createdAt ?? DateTime.Now);
        return line;
    }
}
