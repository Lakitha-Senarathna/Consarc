using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.System;

public sealed class SystemErrorReportDto
{
    public long Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? StackTrace { get; init; }
    public string? Source { get; init; }
    public ErrorSeverity Severity { get; init; }
    public bool IsResolved { get; init; }
    public DateTime OccurredAtUtc { get; init; }
}