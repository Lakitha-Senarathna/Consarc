namespace TruckMate.Application.DTOs.Mobile;

public sealed class MobileTransactionSyncDto
{
    public string TransactionNo { get; set; } = string.Empty;
    public string? VehicleNo { get; set; }
    public string? SupplierName { get; set; }
    public string? MaterialName { get; set; }
    public decimal FirstWeight { get; set; }
    public decimal? SecondWeight { get; set; }
    public decimal? NetWeight { get; set; }
    public string? FirstWeightRemark { get; set; }
    public string? SecondWeightRemark { get; set; }
    public string? OperatorName { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime FirstWeightAt { get; set; }
    public DateTime? SecondWeightAt { get; set; }
}