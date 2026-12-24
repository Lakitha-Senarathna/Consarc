using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class ErpSyncOutbox : AuditableEntity<long>
{
    public long WeighTransactionId { get; private set; }
    public string TransactionNumber { get; private set; } = string.Empty;
    /// <summary>Legacy completed-transaction rows reference their ERP profile. Gate Pass rows have none (null).</summary>
    public int? ErpIntegrationProfileId { get; private set; }
    public ErpSyncOperationType OperationType { get; private set; }
    public ErpSyncStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public int MaxRetryCount { get; private set; }
    public DateTime? NextAttemptAtUtc { get; private set; }
    public DateTime? ProcessingStartedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public DateTime? LastAttemptAtUtc { get; private set; }
    public string ExternalReference { get; private set; } = string.Empty;
    public string? ExternalRecordId { get; private set; }
    public string PayloadSnapshot { get; private set; } = string.Empty;
    public string PayloadHash { get; private set; } = string.Empty;
    public string CanonicalTransactionSnapshotJson { get; private set; } = string.Empty;
    public int? LastStatusCode { get; private set; }
    public string? LastErrorMessage { get; private set; }
    public string? LastResponseSnapshot { get; private set; }
    public string ProfileSnapshotJson { get; private set; } = string.Empty;
    public string? EncryptedCredentialSnapshot { get; private set; }
    public int ManualRetryCount { get; private set; }

    /// <summary>Gate Pass jobs only: the Gate Pass this job belongs to (monitor display, gross-before-tare lookups).</summary>
    public string? GatePassNumber { get; private set; }

    /// <summary>Gate Pass jobs only: version of the ERP mapping configuration the payload was built with.</summary>
    public int? ConfigVersion { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    private ErpSyncOutbox() { }

    public ErpSyncOutbox(
        long weighTransactionId,
        string transactionNumber,
        int erpIntegrationProfileId,
        ErpSyncOperationType operationType,
        int maxRetryCount,
        string payloadSnapshot,
        string payloadHash,
        string canonicalTransactionSnapshotJson,
        string profileSnapshotJson,
        string? encryptedCredentialSnapshot,
        DateTime? createdAt = null,
        string? externalReference = null)
    {
        if (weighTransactionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(weighTransactionId));
        if (erpIntegrationProfileId <= 0)
            throw new ArgumentOutOfRangeException(nameof(erpIntegrationProfileId));
        if (maxRetryCount < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRetryCount));

        WeighTransactionId = weighTransactionId;
        TransactionNumber = ValidateRequired(transactionNumber, nameof(transactionNumber));
        ErpIntegrationProfileId = erpIntegrationProfileId;
        OperationType = operationType;
        MaxRetryCount = maxRetryCount;
        PayloadSnapshot = ValidateRequired(payloadSnapshot, nameof(payloadSnapshot));
        PayloadHash = ValidateRequired(payloadHash, nameof(payloadHash));
        CanonicalTransactionSnapshotJson = ValidateRequired(canonicalTransactionSnapshotJson, nameof(canonicalTransactionSnapshotJson));
        ProfileSnapshotJson = ValidateRequired(profileSnapshotJson, nameof(profileSnapshotJson));
        EncryptedCredentialSnapshot = NormalizeOptional(encryptedCredentialSnapshot);
        ExternalReference = string.IsNullOrWhiteSpace(externalReference)
            ? $"TRUCKMATE-{weighTransactionId}-{TransactionNumber}"
            : externalReference.Trim();

        Status = ErpSyncStatus.Pending;
        CreatedAtUtc = createdAt ?? DateTime.Now;
        NextAttemptAtUtc = CreatedAtUtc;
        SetCreated(createdAt: CreatedAtUtc);
    }

    /// <summary>
    /// Creates a Gate Pass sync job (gross or tare). The mapping configuration it was built with travels in
    /// <paramref name="configSnapshotJson"/>; the weights it will send live in <paramref name="canonicalSnapshotJson"/>
    /// so a retry can never read or change the transaction's weights.
    /// </summary>
    public static ErpSyncOutbox CreateGatePassJob(
        long weighTransactionId,
        string transactionNumber,
        ErpSyncOperationType operationType,
        string gatePassNumber,
        int configVersion,
        int maxRetryCount,
        string payloadSnapshot,
        string canonicalSnapshotJson,
        string configSnapshotJson,
        DateTime createdAt,
        string externalReference)
    {
        if (operationType is not (ErpSyncOperationType.GatePassGross or ErpSyncOperationType.GatePassTare))
            throw new ArgumentOutOfRangeException(nameof(operationType));
        if (weighTransactionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(weighTransactionId));
        if (maxRetryCount < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRetryCount));

        var payload = ValidateRequired(payloadSnapshot, nameof(payloadSnapshot));
        var outbox = new ErpSyncOutbox
        {
            WeighTransactionId = weighTransactionId,
            TransactionNumber = ValidateRequired(transactionNumber, nameof(transactionNumber)),
            ErpIntegrationProfileId = null,
            OperationType = operationType,
            MaxRetryCount = maxRetryCount,
            PayloadSnapshot = payload,
            PayloadHash = ComputeHash(payload),
            CanonicalTransactionSnapshotJson = ValidateRequired(canonicalSnapshotJson, nameof(canonicalSnapshotJson)),
            ProfileSnapshotJson = ValidateRequired(configSnapshotJson, nameof(configSnapshotJson)),
            GatePassNumber = ValidateRequired(gatePassNumber, nameof(gatePassNumber)),
            ConfigVersion = configVersion,
            ExternalReference = ValidateRequired(externalReference, nameof(externalReference)),
            Status = ErpSyncStatus.Pending
        };
        outbox.SetCreated(createdAt: createdAt);
        outbox.NextAttemptAtUtc = createdAt;
        return outbox;
    }

    /// <summary>The ERP needs a person to look at this item. Never retried automatically.</summary>
    public void MarkNeedsReview(int? statusCode, string? message, string? responseSnapshot, DateTime utcNow)
    {
        if (Status != ErpSyncStatus.Processing)
            throw new InvalidOperationException("Only processing ERP sync records can be sent for review.");

        Status = ErpSyncStatus.NeedsReview;
        LastStatusCode = statusCode;
        LastErrorMessage = NormalizeOptional(message) ?? "ERP sync needs review.";
        LastResponseSnapshot = NormalizeOptional(responseSnapshot);
        ProcessingStartedAtUtc = null;
        NextAttemptAtUtc = null;
        LastAttemptAtUtc ??= utcNow;
    }

    /// <summary>A person confirmed that the ERP already holds this weight under <paramref name="externalRecordId"/>.</summary>
    public void ConfirmDeliveredByReview(string externalRecordId, DateTime utcNow)
    {
        if (Status is not (ErpSyncStatus.NeedsReview or ErpSyncStatus.PermanentlyFailed or ErpSyncStatus.Failed))
            throw new InvalidOperationException("Only items that need review or failed can be confirmed as delivered.");

        ExternalRecordId = ValidateRequired(externalRecordId, nameof(externalRecordId));
        Status = ErpSyncStatus.Succeeded;
        CompletedAtUtc = utcNow;
        NextAttemptAtUtc = null;
        ProcessingStartedAtUtc = null;
        LastErrorMessage = null;
        LastModifiedAtUtc = utcNow;
    }

    /// <summary>Stores a (re)built Gate Pass payload. Only for items that are neither being sent nor delivered.</summary>
    public void SetGatePassPayload(string payloadSnapshot, int? configVersion, string? configSnapshotJson, DateTime utcNow)
    {
        if (Status is ErpSyncStatus.Succeeded or ErpSyncStatus.Processing)
            throw new InvalidOperationException("This ERP sync record cannot change its payload.");

        PayloadSnapshot = ValidateRequired(payloadSnapshot, nameof(payloadSnapshot));
        PayloadHash = ComputeHash(PayloadSnapshot);
        if (configVersion.HasValue)
            ConfigVersion = configVersion;
        if (!string.IsNullOrWhiteSpace(configSnapshotJson))
            ProfileSnapshotJson = configSnapshotJson;
        LastModifiedAtUtc = utcNow;
    }

    private static string ComputeHash(string value) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

    public void MarkProcessing(DateTime utcNow)
    {
        EnsureProcessEligible(utcNow);

        Status = ErpSyncStatus.Processing;
        AttemptCount++;
        ProcessingStartedAtUtc = utcNow;
        LastAttemptAtUtc = utcNow;
        NextAttemptAtUtc = null;
        LastErrorMessage = null;
    }

    public void MarkSucceeded(int? statusCode, string? responseSnapshot, string? externalRecordId, DateTime utcNow)
    {
        if (Status != ErpSyncStatus.Processing)
            throw new InvalidOperationException("Only processing ERP sync records can succeed.");

        Status = ErpSyncStatus.Succeeded;
        LastStatusCode = statusCode;
        LastResponseSnapshot = NormalizeOptional(responseSnapshot);
        ExternalRecordId = NormalizeOptional(externalRecordId);
        CompletedAtUtc = utcNow;
        ProcessingStartedAtUtc = null;
        NextAttemptAtUtc = null;
    }

    public void MarkFailed(int? statusCode, string? errorMessage, string? responseSnapshot, DateTime utcNow)
    {
        if (Status != ErpSyncStatus.Processing)
            throw new InvalidOperationException("Only processing ERP sync records can fail.");

        LastStatusCode = statusCode;
        LastErrorMessage = NormalizeOptional(errorMessage) ?? "ERP sync failed.";
        LastResponseSnapshot = NormalizeOptional(responseSnapshot);
        ProcessingStartedAtUtc = null;

        if (AttemptCount >= MaxRetryCount + 1)
        {
            MarkPermanentlyFailed(LastErrorMessage, utcNow);
            return;
        }

        Status = ErpSyncStatus.Failed;
        NextAttemptAtUtc = null;
    }

    public void ScheduleRetry(TimeSpan delay, DateTime utcNow)
    {
        if (Status != ErpSyncStatus.Failed)
            throw new InvalidOperationException("Only failed ERP sync records can be scheduled for retry.");
        if (delay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delay));

        NextAttemptAtUtc = utcNow.Add(delay);
    }

    public void QueueManualRetry(DateTime utcNow)
    {
        if (Status is ErpSyncStatus.Succeeded or ErpSyncStatus.Processing or ErpSyncStatus.Cancelled)
            throw new InvalidOperationException("This ERP sync record cannot be manually retried.");

        ManualRetryCount++;
        AttemptCount = 0;
        Status = ErpSyncStatus.Pending;
        ProcessingStartedAtUtc = null;
        CompletedAtUtc = null;
        CancelledAtUtc = null;
        LastStatusCode = null;
        LastErrorMessage = null;
        LastResponseSnapshot = null;
        NextAttemptAtUtc = utcNow;
        LastModifiedAtUtc = utcNow;
    }

    public void RegeneratePayload(
        string payloadSnapshot,
        string payloadHash,
        string profileSnapshotJson,
        string? encryptedCredentialSnapshot,
        DateTime utcNow)
    {
        if (Status is ErpSyncStatus.Succeeded or ErpSyncStatus.Processing)
            throw new InvalidOperationException("This ERP sync record cannot be regenerated.");

        PayloadSnapshot = ValidateRequired(payloadSnapshot, nameof(payloadSnapshot));
        PayloadHash = ValidateRequired(payloadHash, nameof(payloadHash));
        ProfileSnapshotJson = ValidateRequired(profileSnapshotJson, nameof(profileSnapshotJson));
        EncryptedCredentialSnapshot = NormalizeOptional(encryptedCredentialSnapshot);
        AttemptCount = 0;
        Status = ErpSyncStatus.Pending;
        ProcessingStartedAtUtc = null;
        CompletedAtUtc = null;
        CancelledAtUtc = null;
        LastStatusCode = null;
        LastErrorMessage = null;
        LastResponseSnapshot = null;
        NextAttemptAtUtc = utcNow;
        LastModifiedAtUtc = utcNow;
    }

    public void MarkPermanentlyFailed(string? errorMessage, DateTime utcNow)
    {
        Status = ErpSyncStatus.PermanentlyFailed;
        LastErrorMessage = NormalizeOptional(errorMessage) ?? "ERP sync permanently failed.";
        ProcessingStartedAtUtc = null;
        NextAttemptAtUtc = null;
        CompletedAtUtc = null;
        LastAttemptAtUtc ??= utcNow;
    }

    public void Cancel(DateTime utcNow)
    {
        if (Status == ErpSyncStatus.Succeeded)
            throw new InvalidOperationException("Succeeded ERP sync records cannot be cancelled.");
        if (Status == ErpSyncStatus.Processing)
            throw new InvalidOperationException("Processing ERP sync records cannot be cancelled.");

        Status = ErpSyncStatus.Cancelled;
        CancelledAtUtc = utcNow;
        NextAttemptAtUtc = null;
        ProcessingStartedAtUtc = null;
    }

    public void RecoverStaleProcessing(DateTime utcNow, TimeSpan processingTimeout)
    {
        if (Status != ErpSyncStatus.Processing || !ProcessingStartedAtUtc.HasValue)
            return;

        if (ProcessingStartedAtUtc.Value > utcNow.Subtract(processingTimeout))
            return;

        Status = AttemptCount >= MaxRetryCount + 1
            ? ErpSyncStatus.PermanentlyFailed
            : ErpSyncStatus.Failed;
        LastErrorMessage = "Recovered stale ERP sync processing item after application restart.";
        ProcessingStartedAtUtc = null;
        NextAttemptAtUtc = Status == ErpSyncStatus.Failed ? utcNow : null;
    }

    private void EnsureProcessEligible(DateTime utcNow)
    {
        if (Status is ErpSyncStatus.Succeeded or ErpSyncStatus.Cancelled or ErpSyncStatus.PermanentlyFailed or ErpSyncStatus.NeedsReview)
            throw new InvalidOperationException("This ERP sync record is no longer eligible for processing.");
        if (Status == ErpSyncStatus.Processing)
            throw new InvalidOperationException("This ERP sync record is already processing.");
        if (AttemptCount >= MaxRetryCount + 1)
            throw new InvalidOperationException("This ERP sync record has no attempts remaining.");
        if (NextAttemptAtUtc.HasValue && NextAttemptAtUtc.Value > utcNow)
            throw new InvalidOperationException("This ERP sync record is not due for processing.");
    }

    private static string ValidateRequired(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Value is required.", paramName);

        return value.Trim();
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
