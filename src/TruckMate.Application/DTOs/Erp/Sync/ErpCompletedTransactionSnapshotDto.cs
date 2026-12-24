namespace TruckMate.Application.DTOs.Erp.Sync;

public sealed class ErpCompletedTransactionSnapshotDto
{
    public long WeighTransactionId { get; init; }
    public string TransactionNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public int SupplierId { get; init; }
    public string SupplierCode { get; init; } = string.Empty;
    public string SupplierName { get; init; } = string.Empty;
    public int MaterialId { get; init; }
    public string MaterialCode { get; init; } = string.Empty;
    public string MaterialName { get; init; } = string.Empty;
    public decimal FirstWeight { get; init; }
    public DateTime FirstWeightTimestampUtc { get; init; }
    public decimal? SecondWeight { get; init; }
    public DateTime? SecondWeightTimestampUtc { get; init; }
    public decimal NetWeight { get; init; }
    public string? PurchaseOrderNumber { get; init; }
    public int? BagCount { get; init; }
    public int? BagId { get; init; }
    public string? BagCodeSnapshot { get; init; }
    public string? BagNameSnapshot { get; init; }
    public decimal? BagUnitWeightGrams { get; init; }
    public decimal? BagUnitWeightKilograms { get; init; }
    public decimal BagDeductionKilograms { get; init; }
    public decimal ScaleNetWeightKilograms { get; init; }
    public decimal? FinalNetWeightKilograms { get; init; }
    public decimal TotalBagDeductionKilograms { get; init; }
    public decimal NetAfterBagDeductionKilograms { get; init; }
    public string QualityDeductionMode { get; init; } = "None";
    public decimal? QualityDeductionPercentage { get; init; }
    public decimal? QualityDeductionQuantityKilograms { get; init; }
    public decimal QualityDeductionKilograms { get; init; }
    public IReadOnlyList<ErpBagLineSnapshotDto> BagLines { get; init; } = Array.Empty<ErpBagLineSnapshotDto>();
    public DateTime? CompletedAtUtc { get; init; }
    public long? CompletedByUserId { get; init; }
    public DateTime SnapshotCreatedAtUtc { get; init; }
}

public sealed record ErpBagLineSnapshotDto(
    string Code,
    string Name,
    int Count,
    decimal UnitWeightGrams,
    decimal UnitWeightKilograms,
    decimal DeductionKilograms);
