namespace TruckMate.Application.Features.Transactions.Commands;

public sealed class AppendTransactionRemarkCommand
{
    public string TransactionNumber { get; init; } = string.Empty;
    public string Remark { get; init; } = string.Empty;
}