using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.SuperAdmin;

public sealed class OutputJobDto
{
    public long Id { get; init; }
    public string JobType { get; init; } = string.Empty;
    public string TransactionNumber { get; init; } = string.Empty;
    public OutputJobStatus Status { get; init; }
    public int Attempts { get; init; }
    public int MaxAttempts { get; init; }
    public string? LastError { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
}
