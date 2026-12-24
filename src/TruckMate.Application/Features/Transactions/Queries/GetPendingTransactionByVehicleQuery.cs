namespace TruckMate.Application.Features.Transactions.Queries;

public sealed class GetPendingTransactionByVehicleQuery
{
    public string VehicleNumber { get; init; } = string.Empty;
}