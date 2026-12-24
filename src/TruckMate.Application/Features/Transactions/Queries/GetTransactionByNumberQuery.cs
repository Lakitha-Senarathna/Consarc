namespace TruckMate.Application.Features.Transactions.Queries;

public sealed class GetTransactionByNumberQuery
{
    public string TransactionNumber { get; init; } = string.Empty;
}