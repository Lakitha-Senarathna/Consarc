using TruckMate.Domain.Enums;
using System.Linq;

namespace TruckMate.Application.DTOs.Transactions;

public sealed class WeighTransactionDto
{
    public long Id { get; init; }
    public string TransactionNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public DirectionType DirectionType { get; init; }
    public TransactionStatus Status { get; init; }
    public string Direction => DirectionDisplayValue;
    public string DirectionDisplayValue => DirectionType.ToDisplayText();

    public int? DirectionOptionId { get; init; }
    public string? DirectionOptionName { get; init; }
    public string SubType => DirectionOptionDisplayName;
    public string TransactionType => DirectionOptionDisplayName;
    public string DirectionOptionDisplayName => ToDisplayText(DirectionOptionName);

    public int SupplierId { get; init; }
    public int MaterialId { get; init; }
    public int? TransporterId { get; init; }

    public string SupplierName { get; init; } = string.Empty;
    public string MaterialName { get; init; } = string.Empty;
    public string? TransporterName { get; init; }
    public string SupplierDisplayName => ToDisplayText(SupplierName);
    public string MaterialDisplayName => ToDisplayText(MaterialName);
    public string TransporterDisplayName => ToDisplayText(TransporterName);

    public int? DriverId { get; init; }
    public string? DriverName { get; init; }
    public string DriverDisplayName => ToDisplayText(DriverName);

    public string? JobNo { get; init; }
    public string? PurchaseOrderNumber { get; init; }
    public int? BagCount { get; init; }
    public IReadOnlyList<TransactionBagLineDto> BagLines { get; init; } = Array.Empty<TransactionBagLineDto>();
    public bool IsPurchaseOrderNumberLocked => !string.IsNullOrWhiteSpace(PurchaseOrderNumber);
    public bool IsBagCountLocked => BagCount.HasValue;

    public decimal FirstWeight { get; init; }
    public DateTime FirstWeightDateTimeUtc { get; init; }
    public DateTime FirstWeightAt => FirstWeightDateTimeUtc;
    public decimal? SecondWeight { get; init; }
    public DateTime? SecondWeightDateTimeUtc { get; init; }
    public DateTime? SecondWeightAt => SecondWeightDateTimeUtc;
    public decimal? NetWeight { get; init; }
    public decimal? ScaleNetWeightKg { get; init; }
    public decimal? BagDeductionKg { get; init; }
    public decimal? FinalNetWeightKg { get; init; }
    public decimal? NetAfterBagDeductionKg { get; init; }
    public QualityDeductionMode QualityDeductionMode { get; init; }
    public decimal? QualityDeductionPercentage { get; init; }
    public decimal? QualityDeductionQuantityKg { get; init; }
    public decimal QualityDeductionKg { get; init; }
    public string? BagCode { get; init; }
    public string? BagName { get; init; }
    public decimal? BagUnitWeightGrams { get; init; }
    public decimal ScaleNetWeightDisplay => ScaleNetWeightKg ?? NetWeight ?? 0m;
    public decimal BagDeductionDisplay => BagDeductionKg ?? 0m;
    public decimal FinalNetWeightDisplay => FinalNetWeightKg ?? NetWeight ?? 0m;

    // ERP Gate Pass (all null for transactions weighed without the integration).
    public string? GatePassNumber { get; init; }
    public string? ErpFlow { get; init; }
    public string? ErpOperationCode { get; init; }
    public string? ErpDocumentKind { get; init; }
    public string? ErpRecordNumber { get; init; }
    public string? TransferNumber { get; init; }
    public bool HasGatePass => !string.IsNullOrWhiteSpace(GatePassNumber);
    public string GatePassDisplay => ToDisplayText(GatePassNumber);
    public string ErpRecordDisplay => ToDisplayText(ErpRecordNumber);

    public bool IsFirstWeightPrinted { get; init; }
    public bool IsManualEntry { get; init; }
    public int OperatorId { get; init; }
    public string? OperatorName { get; init; }
    public string OperatorDisplayName => ToDisplayText(OperatorName);

    public TicketPrintMode PrintMode { get; init; }
    public IReadOnlyCollection<PdfLogDto> PdfLogs { get; init; } = Array.Empty<PdfLogDto>();

    public IReadOnlyCollection<TransactionRemarkDto> Remarks { get; init; } = Array.Empty<TransactionRemarkDto>();
    public IReadOnlyCollection<WeightSnapshotDto> Snapshots { get; init; } = Array.Empty<WeightSnapshotDto>();

    

    public string? FirstWeightRemark =>
        Remarks?
            .FirstOrDefault(x => x.IsInitial)
            ?.Text;
    public string FirstWeightRemarkDisplay => ToDisplayText(FirstWeightRemark);

    public string? SecondWeightRemark =>
        Remarks?
            .FirstOrDefault(x => !x.IsInitial)
            ?.Text;
    public string SecondWeightRemarkDisplay => ToDisplayText(SecondWeightRemark);

    private static string ToDisplayText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();
    }
}
