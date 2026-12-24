using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Erp.Sync;

public sealed class ErpProfileSnapshotDto
{
    public int ProfileId { get; init; }
    public string ProfileName { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public bool IsActive { get; init; }
    public bool TransactionPostEnabled { get; init; }
    public string? TransactionPostEndpoint { get; init; }
    public string TransactionHttpMethod { get; init; } = "POST";
    public string ContentType { get; init; } = "application/json";
    public string ApiKeyHeaderName { get; init; } = "x-api-key";
    public int RequestTimeoutSeconds { get; init; }
    public int WorkerPollingSeconds { get; init; }
    public int ProcessingRecoveryMinutes { get; init; }
    public int MaxRetryCount { get; init; }
    public int RetryDelay1Seconds { get; init; }
    public int RetryDelay2Seconds { get; init; }
    public int RetryDelay3Seconds { get; init; }
    public int RetryDelay4Seconds { get; init; }
    /// <summary>Display-safe headers: secret-looking values are masked and must never be sent.</summary>
    public string? TransactionHeadersJson { get; init; }

    /// <summary>
    /// The real configured headers, protected with <c>ISecretProtector</c>. This is what the worker sends;
    /// it is null for rows queued before the field existed.
    /// </summary>
    public string? EncryptedTransactionHeadersJson { get; init; }
    public string? TransactionRequestMappingJson { get; init; }
    public string OutboundDateTimeFormat { get; init; } = "yyyy-MM-dd HH:mm:ss";
    public OptionalFieldBehavior OptionalFieldBehavior { get; init; }
    public DateTime SnapshotCreatedAtUtc { get; init; }
}
