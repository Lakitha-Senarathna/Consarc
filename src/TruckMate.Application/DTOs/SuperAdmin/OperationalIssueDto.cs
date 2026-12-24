using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.SuperAdmin;

public sealed class OperationalIssueDto
{
    public string Category { get; init; } = string.Empty;
    public ErrorSeverity Severity { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public int Count { get; init; }
    public DateTime? LastSeenUtc { get; init; }
    public string? RecoveryAction { get; init; }
}
