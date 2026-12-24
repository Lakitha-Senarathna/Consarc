using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Erp;

public sealed class ErpTransactionPostClient : IErpTransactionPostClient
{
    private const int ResponsePreviewLimit = 64 * 1024;

    private readonly HttpClient _httpClient;
    private readonly ISecretProtector _secretProtector;
    private readonly ILogger<ErpTransactionPostClient> _logger;

    public ErpTransactionPostClient(
        HttpClient httpClient,
        ISecretProtector secretProtector,
        ILogger<ErpTransactionPostClient> logger)
    {
        _httpClient = httpClient;
        _secretProtector = secretProtector;
        _logger = logger;
    }

    public async Task<ErpTransactionPostResult> SendAsync(
        ErpSyncOutbox outbox,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outbox);

        var stopwatch = Stopwatch.StartNew();

        // Defensive: a row queued without a generated payload (invalid ERP configuration) is never sent.
        if (ErpOutboxPayloads.IsPayloadNotGenerated(outbox.PayloadSnapshot))
            return Failure("Configuration", ErpOutboxPayloads.RegenerateRequiredMessage, stopwatch.Elapsed);

        ErpProfileSnapshotDto snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<ErpProfileSnapshotDto>(
                outbox.ProfileSnapshotJson,
                ErpJsonHelper.JsonOptions) ?? throw new InvalidOperationException("ERP profile snapshot is invalid.");

            Validate(snapshot);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return Failure("Configuration", ex.Message, stopwatch.Elapsed);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(snapshot.RequestTimeoutSeconds));

        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(snapshot.TransactionHttpMethod), snapshot.TransactionPostEndpoint);
            ApplyHeaders(request, snapshot);
            // Stable across retries (derived from the transaction id/number). Delivery is at-least-once:
            // remote exactly-once holds only if Odoo enforces this key (or a business key in the body), and
            // how it answers a replayed request (409/422/200) must be confirmed with Odoo before relying on it.
            if (!request.Headers.Contains("Idempotency-Key"))
                request.Headers.TryAddWithoutValidation("Idempotency-Key", outbox.ExternalReference);

            if (!string.IsNullOrWhiteSpace(snapshot.ApiKeyHeaderName) &&
                string.IsNullOrWhiteSpace(outbox.EncryptedCredentialSnapshot))
            {
                stopwatch.Stop();
                return Failure("Configuration", "ERP API key is missing from the queued credential snapshot.", stopwatch.Elapsed);
            }

            if (!string.IsNullOrWhiteSpace(snapshot.ApiKeyHeaderName))
            {
                request.Headers.TryAddWithoutValidation(
                    snapshot.ApiKeyHeaderName,
                    _secretProtector.Unprotect(outbox.EncryptedCredentialSnapshot!));
            }

            request.Content = new StringContent(outbox.PayloadSnapshot, Encoding.UTF8, snapshot.ContentType);

            using var response = await _httpClient.SendAsync(request, timeoutCts.Token);
            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            var limitedBody = Limit(body);
            stopwatch.Stop();

            _logger.LogInformation(
                "ERP transaction POST completed. OutboxId={OutboxId}; StatusCode={StatusCode}; ElapsedMs={ElapsedMs}",
                outbox.Id,
                (int)response.StatusCode,
                stopwatch.ElapsedMilliseconds);

            return new ErpTransactionPostResult
            {
                IsSuccess = response.IsSuccessStatusCode,
                StatusCode = (int)response.StatusCode,
                ResponseSnapshot = ErpJsonHelper.MaskSecretsInJson(limitedBody),
                ExternalRecordId = ExtractExternalRecordId(limitedBody),
                ErrorType = response.IsSuccessStatusCode ? null : "HttpStatus",
                ErrorMessage = response.IsSuccessStatusCode ? null : $"ERP returned HTTP {(int)response.StatusCode}.",
                Elapsed = stopwatch.Elapsed,
                RetryAfter = response.IsSuccessStatusCode ? null : ReadRetryAfter(response)
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return Failure("Timeout", $"Request timed out after {snapshot.RequestTimeoutSeconds} seconds.", stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "ERP transaction POST failed before receiving a response. OutboxId={OutboxId}", outbox.Id);
            return Failure(ex.GetType().Name, ex.Message, stopwatch.Elapsed);
        }
    }

    private static void Validate(ErpProfileSnapshotDto snapshot)
    {
        if (!snapshot.TransactionPostEnabled)
            throw new InvalidOperationException("ERP transaction POST endpoint is disabled in the queued profile snapshot.");

        if (!string.Equals(snapshot.TransactionHttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("ERP transaction HTTP method must be POST.");

        if (string.IsNullOrWhiteSpace(snapshot.TransactionPostEndpoint) ||
            !Uri.TryCreate(snapshot.TransactionPostEndpoint, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException("ERP transaction POST endpoint is missing or invalid.");
        }

        if (snapshot.RequestTimeoutSeconds <= 0)
            throw new InvalidOperationException("ERP request timeout must be greater than zero.");
    }

    private void ApplyHeaders(HttpRequestMessage request, ErpProfileSnapshotDto snapshot)
    {
        foreach (var (name, value) in ResolveHeaders(snapshot))
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            request.Headers.TryAddWithoutValidation(name, value);
        }

        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>
    /// Real configured header values come from the protected copy. The display copy
    /// (<see cref="ErpProfileSnapshotDto.TransactionHeadersJson"/>) has secret-looking values masked as "***";
    /// for rows queued before the protected copy existed, those masked placeholders are skipped instead of being
    /// sent as if they were credentials.
    /// </summary>
    private Dictionary<string, string> ResolveHeaders(ErpProfileSnapshotDto snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.EncryptedTransactionHeadersJson))
            return ErpJsonHelper.ParseStringMap(_secretProtector.Unprotect(snapshot.EncryptedTransactionHeadersJson));

        var legacy = ErpJsonHelper.ParseStringMap(snapshot.TransactionHeadersJson);
        foreach (var name in legacy
                     .Where(x => string.Equals(x.Value, ErpJsonHelper.MaskedValue, StringComparison.Ordinal))
                     .Select(x => x.Key)
                     .ToArray())
        {
            legacy.Remove(name);
        }

        return legacy;
    }

    private static string? ExtractExternalRecordId(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
            return null;

        try
        {
            using var document = JsonDocument.Parse(responseBody);
            return TryGetString(document.RootElement, "id")
                ?? TryGetString(document.RootElement, "record_id")
                ?? TryGetString(document.RootElement, "external_id")
                ?? TryGetString(document.RootElement, "erp_id")
                ?? TryGetNestedString(document.RootElement, "result", "id");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Number => property.ToString(),
            _ => null
        };
    }

    private static string? TryGetNestedString(JsonElement element, string parentName, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(parentName, out var parent))
        {
            return null;
        }

        return TryGetString(parent, propertyName);
    }

    private static string Limit(string value)
    {
        return value.Length <= ResponsePreviewLimit ? value : value[..ResponsePreviewLimit];
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is TimeSpan delta)
            return delta;

        if (header?.Date is DateTimeOffset date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : null;
        }

        return null;
    }

    private static ErpTransactionPostResult Failure(string errorType, string errorMessage, TimeSpan elapsed)
    {
        return new ErpTransactionPostResult
        {
            IsSuccess = false,
            ErrorType = errorType,
            ErrorMessage = errorMessage,
            Elapsed = elapsed
        };
    }
}
