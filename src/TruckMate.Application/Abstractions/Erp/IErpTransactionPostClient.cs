using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Erp;

public sealed class ErpTransactionPostResult
{
    public bool IsSuccess { get; init; }
    public int? StatusCode { get; init; }
    public string? ResponseSnapshot { get; init; }
    public string? ExternalRecordId { get; init; }
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public TimeSpan Elapsed { get; init; }

    /// <summary>Server-requested wait from a Retry-After header (429/503), when present.</summary>
    public TimeSpan? RetryAfter { get; init; }
}

public interface IErpTransactionPostClient
{
    Task<ErpTransactionPostResult> SendAsync(
        ErpSyncOutbox outbox,
        CancellationToken cancellationToken = default);
}
