namespace TruckMate.Application.DTOs.Reports;

public enum TransactionReportType
{
    AllTransactions = 1,
    PendingOnly = 2,
    CompletedOnly = 3,
    CancelledOnly = 4,
    VehicleWise = 5,
    SupplierWise = 6,
    MaterialWise = 7,
    TransporterWise = 8,
    GoodsReceiptOnly = 9,
    GoodsDispatchOnly = 10
}