using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class PdfGenerationJob : AuditableEntity<long>
{
    public long WeighTransactionId { get; private set; }
    public string TransactionNumber { get; private set; } = string.Empty;
    public PdfVersionType VersionType { get; private set; }
    public OutputJobStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public int MaxAttempts { get; private set; }
    public string? LastError { get; private set; }
    public string? FinalFilePath { get; private set; }
    public DateTime CreatedAtJobUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public DateTime? NextAttemptAtUtc { get; private set; }
    public DateTime? LockedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public int? RequestedByUserId { get; private set; }

    private PdfGenerationJob() { }

    public PdfGenerationJob(
        long weighTransactionId,
        string transactionNumber,
        PdfVersionType versionType,
        int? requestedByUserId,
        int maxAttempts = 5,
        DateTime? createdAt = null)
    {
        if (weighTransactionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(weighTransactionId));

        if (string.IsNullOrWhiteSpace(transactionNumber))
            throw new ArgumentException("Transaction number is required.", nameof(transactionNumber));

        if (maxAttempts <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        WeighTransactionId = weighTransactionId;
        TransactionNumber = transactionNumber.Trim();
        VersionType = versionType;
        RequestedByUserId = requestedByUserId;
        MaxAttempts = maxAttempts;
        Status = OutputJobStatus.Pending;

        var now = createdAt ?? DateTime.Now;
        CreatedAtJobUtc = now;
        UpdatedAtUtc = now;
        NextAttemptAtUtc = now;
        SetCreated(createdAt: now);
    }

    public void Start(DateTime utcNow)
    {
        Status = OutputJobStatus.InProgress;
        Attempts++;
        LockedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
        LastError = null;
    }

    public void Complete(string finalFilePath, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(finalFilePath))
            throw new ArgumentException("Final PDF path is required.", nameof(finalFilePath));

        Status = OutputJobStatus.Succeeded;
        FinalFilePath = finalFilePath.Trim();
        CompletedAtUtc = utcNow;
        LockedAtUtc = null;
        UpdatedAtUtc = utcNow;
        LastError = null;
    }

    public void Fail(string error, DateTime utcNow, TimeSpan retryDelay)
    {
        LastError = string.IsNullOrWhiteSpace(error) ? "Unknown PDF generation failure." : error.Trim();
        LockedAtUtc = null;
        UpdatedAtUtc = utcNow;

        if (Attempts >= MaxAttempts)
        {
            Status = OutputJobStatus.Failed;
            NextAttemptAtUtc = null;
            return;
        }

        Status = OutputJobStatus.Pending;
        NextAttemptAtUtc = utcNow.Add(retryDelay);
    }

    public void ResetForRetry(DateTime utcNow)
    {
        Status = OutputJobStatus.Pending;
        NextAttemptAtUtc = utcNow;
        LockedAtUtc = null;
        UpdatedAtUtc = utcNow;
        LastError = null;
    }
}
