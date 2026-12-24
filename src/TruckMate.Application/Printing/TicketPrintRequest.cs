using TruckMate.Domain.Enums;

namespace TruckMate.Application.Printing;

public sealed class TicketPrintRequest
{
    public TicketPrintLayout Layout { get; init; }
    public string DocumentName { get; init; } = string.Empty;
    public string? PreferredPrinterName { get; init; }

    public string FirstWeightRemark { get; init; } = string.Empty;
    public string SecondWeightRemark { get; init; } = string.Empty;

    public string CompanyName { get; init; } = string.Empty;
    public string CompanyAddress { get; init; } = string.Empty;
    public string? CompanyContact { get; init; }

    public string TransactionNumber { get; init; } = string.Empty;
    public string PurchaseOrderNumber { get; init; } = string.Empty;
    public string BagCountText { get; init; } = string.Empty;
    public string BagSummaryText { get; init; } = string.Empty;
    public string DirectionText { get; init; } = string.Empty;
    public string DirectionSubType { get; init; } = string.Empty;

    public string Supplier { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public string Material { get; init; } = string.Empty;
    public string Transporter { get; init; } = string.Empty;
    public string Driver { get; init; } = string.Empty;

    public string OperatorName { get; init; } = string.Empty;

    public string DateTimeInText { get; init; } = string.Empty;
    public string DateTimeOutText { get; init; } = string.Empty;

    public string FirstWeightText { get; init; } = string.Empty;
    public string SecondWeightText { get; init; } = string.Empty;
    public string NetWeightText { get; init; } = string.Empty;
    public string ScaleNetWeightText { get; init; } = string.Empty;
    public string BagDeductionText { get; init; } = string.Empty;
    public string QualityDeductionText { get; init; } = string.Empty;
    public string NetAfterBagsText { get; init; } = string.Empty;
    public string FinalNetWeightText { get; init; } = string.Empty;
    public string BagUnitWeightText { get; init; } = string.Empty;

    public string Remark { get; init; } = string.Empty;
    public string CopyTag { get; init; } = string.Empty;

    public IReadOnlyCollection<string> SnapshotPaths { get; init; } = Array.Empty<string>();
}
