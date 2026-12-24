namespace TruckMate.Application.Abstractions.Erp;

public enum ErpDeliveryOutcome
{
    /// <summary>The ERP accepted the transaction (2xx).</summary>
    Succeeded = 1,

    /// <summary>Transient: the worker should try again later with its normal backoff.</summary>
    Retry = 2,

    /// <summary>
    /// Retrying the same request cannot succeed (bad request, bad credentials, wrong endpoint, rejected payload,
    /// configuration problem). The row stops and shows as failed for a person to resolve.
    /// </summary>
    PermanentFailure = 3,

    /// <summary>The ERP confirmed the delivery already exists (only when the duplicate contract is confirmed).</summary>
    DuplicateReconciled = 4
}

/// <summary>
/// Local, ERP-independent classification of a delivery attempt. TruckMate keeps delivery AT-LEAST-ONCE with a
/// stable Idempotency-Key; exactly-once only holds if Odoo enforces that key (or a business key in the body).
/// </summary>
public static class ErpDeliveryClassifier
{
    private const int MaxRetryAfterSeconds = 3600;

    /// <summary>
    /// ISOLATED HOOK for the Odoo duplicate-replay contract. It returns false today, so a 409 is NOT treated as
    /// delivered. Once Odoo confirms exactly how a replayed Idempotency-Key is answered (status code and body),
    /// implement the check here and return true for that response; the worker will then mark the row
    /// Succeeded (reconciled) instead of failed.
    /// </summary>
    public static bool IsConfirmedDuplicateReplay(ErpTransactionPostResult result) => false;

    public static ErpDeliveryOutcome Classify(ErpTransactionPostResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsSuccess)
            return ErpDeliveryOutcome.Succeeded;

        if (result.StatusCode is not int status)
        {
            // No HTTP response: network failure, DNS, timeout and cancelled requests are transient.
            // A configuration problem (missing key, invalid snapshot, payload never generated) is not.
            return string.Equals(result.ErrorType, "Configuration", StringComparison.Ordinal)
                ? ErpDeliveryOutcome.PermanentFailure
                : ErpDeliveryOutcome.Retry;
        }

        if (status == 409)
        {
            // Duplicate/conflict: never assumed delivered without a confirmed contract (see the hook above).
            return IsConfirmedDuplicateReplay(result)
                ? ErpDeliveryOutcome.DuplicateReconciled
                : ErpDeliveryOutcome.PermanentFailure;
        }

        if (status is 408 or 429 or >= 500)
            return ErpDeliveryOutcome.Retry;

        // 400, 401, 403, 404, 422 and every other 4xx/3xx: the same request will fail the same way.
        return ErpDeliveryOutcome.PermanentFailure;
    }

    /// <summary>Retry-After to honour for a retryable response, bounded to one hour.</summary>
    public static TimeSpan? GetRetryAfter(ErpTransactionPostResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.RetryAfter is not TimeSpan retryAfter || retryAfter <= TimeSpan.Zero)
            return null;

        var max = TimeSpan.FromSeconds(MaxRetryAfterSeconds);
        return retryAfter > max ? max : retryAfter;
    }

    /// <summary>Operator/Admin-safe explanation stored when a row stops without retrying.</summary>
    public static string DescribePermanentFailure(ErpTransactionPostResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.StatusCode switch
        {
            409 => "ERP reported a conflict or duplicate (HTTP 409). Check in Odoo whether the transaction already exists before retrying.",
            401 or 403 => $"ERP rejected the credentials (HTTP {result.StatusCode}). Correct the ERP API key, then regenerate and retry.",
            404 => "ERP endpoint was not found (HTTP 404). Correct the ERP endpoint, then regenerate and retry.",
            400 or 422 => $"ERP rejected the transaction data (HTTP {result.StatusCode}). It is not retried automatically.",
            int other => $"ERP returned HTTP {other}. It is not retried automatically.",
            null => result.ErrorMessage ?? "ERP delivery cannot be retried automatically."
        };
    }
}
