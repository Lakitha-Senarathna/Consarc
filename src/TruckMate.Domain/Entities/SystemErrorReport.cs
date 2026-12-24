using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class SystemErrorReport : AuditableEntity<long>
{
    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public string? StackTrace { get; private set; }
    public string? Source { get; private set; }
    public ErrorSeverity Severity { get; private set; }
    public bool IsResolved { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }

    private SystemErrorReport() { }

    public SystemErrorReport(
        string title,
        string message,
        string? stackTrace,
        string? source,
        ErrorSeverity severity,
        DateTime occurredAtUtc)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));

        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("Message is required.", nameof(message));

        Title = title.Trim();
        Message = message.Trim();
        StackTrace = string.IsNullOrWhiteSpace(stackTrace) ? null : stackTrace.Trim();
        Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
        Severity = severity;
        OccurredAtUtc = occurredAtUtc;
        IsResolved = false;
    }

    public void MarkResolved()
    {
        IsResolved = true;
    }

    public void Reopen()
    {
        IsResolved = false;
    }
}