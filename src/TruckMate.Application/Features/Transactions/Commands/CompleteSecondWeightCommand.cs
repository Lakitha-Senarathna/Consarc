namespace TruckMate.Application.Features.Transactions.Commands;

public sealed class CompleteSecondWeightCommand
{
    public long TransactionId { get; init; }
    public string? TransactionNumber { get; init; }
    public string VehicleNumber { get; init; } = string.Empty;
    public decimal? ManualWeight { get; init; }
    public bool IsManualEntry { get; init; }
    public string? PurchaseOrderNumber { get; init; }
    public int? BagCount { get; init; }
    public IReadOnlyList<TruckMate.Application.DTOs.Transactions.BagLineInputDto> BagLines { get; init; } = Array.Empty<TruckMate.Application.DTOs.Transactions.BagLineInputDto>();
    public TruckMate.Domain.Enums.QualityDeductionMode QualityDeductionMode { get; init; }
    public decimal? QualityDeductionPercentage { get; init; }
    public decimal? QualityDeductionQuantityKilograms { get; init; }
    public string? AppendRemarks { get; init; }
    public bool PrintFinalTicket { get; init; }
    public bool CaptureSnapshots { get; init; }
}
