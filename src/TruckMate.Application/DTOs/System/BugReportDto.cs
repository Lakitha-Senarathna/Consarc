using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.System;

public sealed class BugReportDto
{
    public long Id { get; init; }
    public int ReportedByUserId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? Notes { get; init; }
    public BugReportStatus Status { get; init; }
    public DateTime ReportedAtUtc { get; init; }
}