using TruckMate.Application.DTOs.Transactions;

namespace TruckMate.Application.DTOs.Reports;

public sealed class TransactionReportResultDto
{
    public int TotalRecords { get; init; }
    public int PendingCount { get; init; }
    public int CompletedCount { get; init; }
    public int CancelledCount { get; init; }
    public decimal TotalNetWeight { get; init; }
    public decimal TotalScaleNetWeight { get; init; }
    public decimal TotalBagDeduction { get; init; }
    public decimal TotalFinalNetWeight { get; init; }

    public IReadOnlyCollection<WeighTransactionDto> Items { get; init; } = Array.Empty<WeighTransactionDto>();
}
