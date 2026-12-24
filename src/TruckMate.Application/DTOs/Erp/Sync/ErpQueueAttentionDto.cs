using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Erp.Sync;

/// <summary>
/// Counts-only view of the ERP outbox for the "Odoo Sync" notification. It deliberately carries no payload,
/// profile snapshot, credential, endpoint or error text, so any signed-in operational user may receive it.
/// <para>
/// Mapping of the existing <see cref="ErpSyncStatus"/> values:
/// Pending = waiting to send; Failed = delivery failed and the worker will retry automatically (retryable);
/// PermanentlyFailed = retries exhausted, needs a person; Processing = being sent right now and only
/// counted when it has been stuck past the stale threshold; Succeeded and Cancelled are never counted.
/// </para>
/// </summary>
public sealed class ErpQueueAttentionDto
{
    /// <summary>A Processing row older than this is treated as stuck. The worker normally recovers it sooner.</summary>
    public static readonly TimeSpan StaleProcessingAfter = TimeSpan.FromMinutes(15);

    public static ErpQueueAttentionDto Empty { get; } = new();

    public int PendingCount { get; init; }
    public int ProcessingCount { get; init; }
    public int StaleProcessingCount { get; init; }
    public int RetryableFailedCount { get; init; }
    public int PermanentFailedCount { get; init; }

    /// <summary>Gate Pass items a person must look at (never retried automatically).</summary>
    public int NeedsReviewCount { get; init; }

    /// <summary>Pending + retryable failed + stale Processing + permanently failed + needs review. Healthy Processing is excluded.</summary>
    public int TotalNeedsAttention => WaitingCount + PermanentFailedCount + NeedsReviewCount;

    public bool HasNeedsAttention => TotalNeedsAttention > 0;
    public bool HasPermanentFailures => PermanentFailedCount > 0 || NeedsReviewCount > 0;

    /// <summary>Items the worker will still send on its own (pending, retryable failed, stuck processing).</summary>
    public int WaitingCount => PendingCount + RetryableFailedCount + StaleProcessingCount;

    /// <summary>
    /// Builds the dto from grouped status counts, so the counting rule is defined once and the repository only
    /// has to run a cheap <c>GROUP BY</c> plus one stale-Processing <c>COUNT</c>.
    /// </summary>
    public static ErpQueueAttentionDto FromCounts(
        IReadOnlyDictionary<ErpSyncStatus, int> statusCounts,
        int staleProcessingCount)
    {
        ArgumentNullException.ThrowIfNull(statusCounts);

        int Count(ErpSyncStatus status) => statusCounts.TryGetValue(status, out var count) ? Math.Max(0, count) : 0;

        var processing = Count(ErpSyncStatus.Processing);
        return new ErpQueueAttentionDto
        {
            PendingCount = Count(ErpSyncStatus.Pending),
            ProcessingCount = processing,
            StaleProcessingCount = Math.Clamp(staleProcessingCount, 0, processing),
            RetryableFailedCount = Count(ErpSyncStatus.Failed),
            PermanentFailedCount = Count(ErpSyncStatus.PermanentlyFailed),
            NeedsReviewCount = Count(ErpSyncStatus.NeedsReview)
        };
    }

    /// <summary>Short badge label, for example "Odoo Sync ⚠ 3". Empty when nothing needs attention.</summary>
    public string BadgeText => HasNeedsAttention ? $"Odoo Sync ⚠ {TotalNeedsAttention:N0}" : string.Empty;

    /// <summary>
    /// Plain-language summary. Failed items are called out explicitly. Empty when nothing needs attention.
    /// </summary>
    public string ToDisplayText()
    {
        if (!HasNeedsAttention)
            return string.Empty;

        if (NeedsReviewCount > 0)
        {
            var failed = PermanentFailedCount > 0 ? $", {PermanentFailedCount:N0} failed" : string.Empty;
            var waiting = WaitingCount > 0 ? $", {WaitingCount:N0} pending" : string.Empty;
            return $"ERP Sync: {NeedsReviewCount:N0} need review{failed}{waiting}.";
        }

        if (PermanentFailedCount > 0 && WaitingCount > 0)
            return $"Odoo Sync: {WaitingCount:N0} pending, {PermanentFailedCount:N0} failed.";

        if (PermanentFailedCount > 0)
        {
            return PermanentFailedCount == 1
                ? "Odoo Sync: 1 transaction failed and needs attention."
                : $"Odoo Sync: {PermanentFailedCount:N0} transactions failed and need attention.";
        }

        return WaitingCount == 1
            ? "Odoo Sync: 1 transaction is waiting to sync."
            : $"Odoo Sync: {WaitingCount:N0} transactions are waiting to sync.";
    }
}
