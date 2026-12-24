using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Reports;

public sealed class TransactionReportFilter
{
    public DateTime? FromDateUtc { get; init; }
    public DateTime? ToDateUtc { get; init; }

    public string? TransactionNumber { get; init; }


    public string? VehicleNumber { get; init; }
    public string? JobNo { get; init; }

    public int? SupplierId { get; init; }
    public int? MaterialId { get; init; }
    public int? TransporterId { get; init; }
    public int? OperatorId { get; init; }

    public DirectionType? DirectionType { get; init; }

    // NEW
    public int? DirectionOptionId { get; init; }

    public TransactionStatus? Status { get; init; }

    public TransactionReportType ReportType { get; init; } = TransactionReportType.AllTransactions;
}
