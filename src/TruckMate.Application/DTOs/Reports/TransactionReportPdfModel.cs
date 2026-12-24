using TruckMate.Application.DTOs.Transactions;

namespace TruckMate.Application.DTOs.Reports;

public sealed class TransactionReportPdfModel
{
    public string DocumentTitle { get; init; } = "Transaction Report";
    public string DocumentNumber { get; init; } = string.Empty;

    public string CompanyName { get; init; } = string.Empty;
    public string CompanyAddress { get; init; } = string.Empty;
    public string? CompanyContact { get; init; }
    public string? LogoPath { get; init; }

    public string FilterSummary { get; init; } = string.Empty;

    public DateTime GeneratedOnLocal { get; init; }

    public int TotalRecords { get; init; }
    public int PendingCount { get; init; }
    public int CompletedCount { get; init; }
    public int CancelledCount { get; init; }
    public decimal TotalNetWeight { get; init; }
    public decimal TotalScaleNetWeight { get; init; }
    public decimal TotalBagDeduction { get; init; }
    public decimal TotalFinalNetWeight { get; init; }

    public IReadOnlyCollection<WeighTransactionDto> Items { get; init; }
        = Array.Empty<WeighTransactionDto>();
}



//using TruckMate.Application.DTOs.Transactions;

//namespace TruckMate.Application.DTOs.Reports;

//public sealed class TransactionReportPdfModel
//{
//    public string Title { get; init; } = "Transaction Report";

//    public DateTime GeneratedOnUtc { get; init; }

//    public IReadOnlyCollection<WeighTransactionDto> Items { get; init; }
//        = Array.Empty<WeighTransactionDto>();

//    public int TotalRecords { get; init; }
//    public decimal TotalNetWeight { get; init; }
//}
