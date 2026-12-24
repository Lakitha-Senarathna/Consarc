using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class ErpSyncAttemptHistory : AuditableEntity<long>
{
    public long ErpSyncOutboxId { get; private set; }
    public int AttemptNumber { get; private set; }
    public DateTime StartedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public long? DurationMilliseconds { get; private set; }
    public string? RequestPayloadSnapshot { get; private set; }
    public string? ResponseSnapshot { get; private set; }
    public int? StatusCode { get; private set; }
    public bool WasSuccessful { get; private set; }
    public string? ErrorType { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTime RetainUntilUtc { get; private set; }

    private ErpSyncAttemptHistory() { }

    private ErpSyncAttemptHistory(
        long erpSyncOutboxId,
        int attemptNumber,
        DateTime startedAtUtc,
        DateTime? completedAtUtc,
        string? requestPayloadSnapshot,
        string? responseSnapshot,
        int? statusCode,
        bool wasSuccessful,
        string? errorType,
        string? errorMessage,
        DateTime? createdAt)
    {
        if (erpSyncOutboxId <= 0)
            throw new ArgumentOutOfRangeException(nameof(erpSyncOutboxId));
        if (attemptNumber <= 0)
            throw new ArgumentOutOfRangeException(nameof(attemptNumber));

        ErpSyncOutboxId = erpSyncOutboxId;
        AttemptNumber = attemptNumber;
        StartedAtUtc = startedAtUtc;
        CompletedAtUtc = completedAtUtc;
        DurationMilliseconds = completedAtUtc.HasValue
            ? Convert.ToInt64((completedAtUtc.Value - startedAtUtc).TotalMilliseconds)
            : null;
        RequestPayloadSnapshot = NormalizeOptional(requestPayloadSnapshot);
        ResponseSnapshot = NormalizeOptional(responseSnapshot);
        StatusCode = statusCode;
        WasSuccessful = wasSuccessful;
        ErrorType = NormalizeOptional(errorType);
        ErrorMessage = NormalizeOptional(errorMessage);

        var now = createdAt ?? DateTime.Now;
        RetainUntilUtc = now.AddDays(90);
        SetCreated(createdAt: now);
    }

    public static ErpSyncAttemptHistory Create(
        long erpSyncOutboxId,
        int attemptNumber,
        DateTime startedAtUtc,
        DateTime? completedAtUtc,
        string? requestPayloadSnapshot,
        string? responseSnapshot,
        int? statusCode,
        bool wasSuccessful,
        string? errorType,
        string? errorMessage,
        DateTime? createdAt = null)
    {
        return new ErpSyncAttemptHistory(
            erpSyncOutboxId,
            attemptNumber,
            startedAtUtc,
            completedAtUtc,
            requestPayloadSnapshot,
            responseSnapshot,
            statusCode,
            wasSuccessful,
            errorType,
            errorMessage,
            createdAt);
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
