namespace TruckMate.Domain.Entities;

public sealed class MobileSyncOutbox
{
    public long Id { get; set; }
    public string TransactionNo { get; set; } = string.Empty;
    public string OperationType { get; set; } = string.Empty; // InsertOrUpdate
    public string PayloadJson { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending"; // Pending, Processing, Synced, Failed
    public int RetryCount { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastTriedAt { get; set; }
    public DateTime? SyncedAt { get; set; }
}