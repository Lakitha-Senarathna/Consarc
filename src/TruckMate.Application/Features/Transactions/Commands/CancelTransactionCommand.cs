namespace TruckMate.Application.Features.Transactions.Commands;

public sealed class CancelTransactionCommand
{
    public string TransactionNumber { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
}