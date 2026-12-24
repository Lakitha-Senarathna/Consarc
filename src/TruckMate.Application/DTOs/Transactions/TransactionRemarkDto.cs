namespace TruckMate.Application.DTOs.Transactions;

public sealed class TransactionRemarkDto
{
    public long Id { get; init; }
    public string Text { get; init; } = string.Empty;
    public bool IsInitial { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}