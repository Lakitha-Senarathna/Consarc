namespace TruckMate.Application.DTOs.Audit;

public sealed class AuditTrailDto
{
    public long Id { get; init; }
    public int? UserId { get; init; }
    public string ActionType { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? OldValue { get; init; }
    public string? NewValue { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}
