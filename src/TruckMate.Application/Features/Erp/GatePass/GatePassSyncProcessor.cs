using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Anpr;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

public enum GatePassAttemptKind
{
    /// <summary>The ERP accepted the weight.</summary>
    Delivered = 1,

    /// <summary>Temporary problem (offline, timeout, 5xx, 429): try again with backoff.</summary>
    Retry = 2,

    /// <summary>The ERP is busy (409 busy): try again after a short controlled delay.</summary>
    RetryBusy = 3,

    /// <summary>Retrying the same request cannot succeed (bad key, rejected data, wrong endpoint).</summary>
    Failed = 4,

    /// <summary>A person must decide (business-state conflict, existing ERP record, missing record reference).</summary>
    NeedsReview = 5
}

/// <summary>A claimed job, ready to be sent outside any database scope.</summary>
public sealed class GatePassSendWork
{
    public long OutboxId { get; init; }
    public ErpSyncOperationType Operation { get; init; }
    public int AttemptNumber { get; init; }
    public DateTime StartedAt { get; init; }
    public string GatePassNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public string DocumentKind { get; init; } = GatePassDocumentKind.Collection;

    public string BaseUrl { get; init; } = string.Empty;
    public string Method { get; init; } = "POST";
    public string Url { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? ApiKey { get; init; }
    public string IdempotencyKey { get; init; } = string.Empty;
    public int TimeoutSeconds { get; init; } = 20;
    public string RecordNumberResponsePath { get; init; } = string.Empty;
    public GatePassConfiguration Configuration { get; init; } = GatePassConfiguration.Default();

    /// <summary>Gross only: ask the ERP first whether an earlier, unconfirmed attempt already arrived.</summary>
    public bool ReconcileFirst { get; init; }

    /// <summary>What the job will send (weights and the record known when it was queued).</summary>
    public GatePassJobSnapshot Snapshot { get; init; } = new();

    /// <summary>Set when the job cannot be sent at all (unreadable configuration or key): the attempt is recorded as failed.</summary>
    public string? PreparationError { get; init; }
}

public sealed class GatePassAttemptResult
{
    public GatePassAttemptKind Kind { get; init; }

    /// <summary>The body actually sent (a repeated collection gross may have been aimed at the existing record).</summary>
    public string? SentBody { get; set; }

    public string Message { get; init; } = string.Empty;
    public int? StatusCode { get; init; }
    public string? ErrorType { get; init; }
    public string? ResponseSnapshot { get; init; }
    public string? RecordNumber { get; init; }
    public TimeSpan? RetryAfter { get; init; }
    public TimeSpan Elapsed { get; init; }
}

/// <summary>
/// Sends queued Gate Pass jobs in three phases so no database connection or transaction is held during an HTTP call:
/// <see cref="ClaimNextAsync"/> (claims one job), <see cref="ExecuteAsync"/> (HTTP only), <see cref="CompleteAsync"/> (records
/// the outcome). The caller runs each phase in its own scope.
/// </summary>
public sealed class GatePassSyncProcessor
{
    private const int ResponseSnapshotLimit = 8 * 1024;

    private readonly IGatePassSettingsRepository _settingsRepository;
    private readonly IErpSyncOutboxRepository _outboxRepository;
    private readonly IErpSyncAttemptHistoryRepository _historyRepository;
    private readonly IWeighTransactionRepository _transactionRepository;
    private readonly IGatePassApiClient _apiClient;
    private readonly ISecretProtector _secretProtector;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDateTimeProvider _dateTimeProvider;

    public GatePassSyncProcessor(
        IGatePassSettingsRepository settingsRepository,
        IErpSyncOutboxRepository outboxRepository,
        IErpSyncAttemptHistoryRepository historyRepository,
        IWeighTransactionRepository transactionRepository,
        IGatePassApiClient apiClient,
        ISecretProtector secretProtector,
        IUnitOfWork unitOfWork,
        IDateTimeProvider dateTimeProvider)
    {
        _settingsRepository = settingsRepository;
        _outboxRepository = outboxRepository;
        _historyRepository = historyRepository;
        _transactionRepository = transactionRepository;
        _apiClient = apiClient;
        _secretProtector = secretProtector;
        _unitOfWork = unitOfWork;
        _dateTimeProvider = dateTimeProvider;
    }

    /// <summary>
    /// How long the worker should wait before looking again. Null when the Gate Pass integration is not enabled (the worker
    /// then keeps its normal pace and does no Gate Pass work).
    /// </summary>
    public async Task<TimeSpan?> GetPollingIntervalAsync(CancellationToken cancellationToken)
    {
        var settings = await _settingsRepository.GetReadOnlyAsync(cancellationToken);
        if (settings is null || !settings.IsEnabled)
            return null;

        try
        {
            var seconds = GatePassConfiguration.FromJson(settings.ConfigJson).Retry.PollingSeconds;
            return TimeSpan.FromSeconds(Math.Clamp(seconds, 2, 300));
        }
        catch (JsonException)
        {
            return TimeSpan.FromSeconds(10);
        }
    }

    // ------------------------------------------------------------------ phase 1: claim

    public async Task<GatePassSendWork?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        var settings = await _settingsRepository.GetReadOnlyAsync(cancellationToken);
        var mode = GatePassSettingsService.DescribeMode(settings);
        if (!mode.IsEnabled || !mode.IsConfigured || settings is null)
            return null;

        var now = _dateTimeProvider.UtcNow;
        var job = await _outboxRepository.GetNextEligibleGatePassAsync(now, cancellationToken);
        if (job is null)
            return null;

        var snapshot = GatePassJobPayloads.ReadSnapshot(job);
        // Any earlier attempt (automatic, manual retry, or one recovered after a crash) may have reached the ERP unnoticed.
        var hadPreviousAttempt = job.AttemptCount > 0 || job.ManualRetryCount > 0;

        string? preparationError = null;
        GatePassConfiguration configuration = GatePassConfiguration.Default();
        string? apiKey = null;
        var url = string.Empty;
        var method = "POST";
        var body = job.PayloadSnapshot;

        try
        {
            configuration = GatePassJobConfig.FromJson(job.ProfileSnapshotJson).Configuration;
            var endpoint = job.OperationType == ErpSyncOperationType.GatePassGross
                ? configuration.GrossEndpointFor(snapshot.DocumentKind)
                : configuration.TareEndpointFor(snapshot.DocumentKind);
            method = endpoint.Method;
            // The connection (address and key) is always the current one, so correcting it fixes queued jobs.
            url = GatePassRequestBuilder.BuildUrl(settings.BaseUrl!, endpoint);
            apiKey = _secretProtector.Unprotect(settings.EncryptedApiKey!);

            if (job.OperationType == ErpSyncOperationType.GatePassTare)
                body = await EnsureTarePayloadAsync(job, configuration, now, cancellationToken) ?? body;
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException or InvalidOperationException)
        {
            preparationError = "The queued ERP job could not be prepared: " + ex.Message;
        }

        if (preparationError is null && GatePassJobPayloads.IsWaitingForGross(body))
            return null; // gross not delivered yet (defensive; the query already waits for it)

        job.MarkProcessing(now);
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsConcurrencyConflict(ex))
        {
            // Another worker claimed it first. Nothing to do.
            _unitOfWork.ClearChanges();
            return null;
        }

        return new GatePassSendWork
        {
            OutboxId = job.Id,
            Operation = job.OperationType,
            AttemptNumber = job.AttemptCount,
            StartedAt = now,
            GatePassNumber = snapshot.GatePassNumber,
            VehicleNumber = snapshot.VehicleNumber,
            DocumentKind = snapshot.DocumentKind,
            BaseUrl = settings.BaseUrl!,
            Method = method,
            Url = url,
            Body = body,
            ApiKey = apiKey,
            IdempotencyKey = job.ExternalReference,
            TimeoutSeconds = configuration.TimeoutSeconds,
            RecordNumberResponsePath = configuration.PostMappingFor(snapshot.DocumentKind).RecordNumberResponsePath,
            Configuration = configuration,
            // Collection gross: ALWAYS check the ERP before repeating it (a gate-pass-only POST may create a second weight record).
            // Dispatch gross: the guide makes a repeat idempotent, so the check is optional.
            ReconcileFirst = job.OperationType == ErpSyncOperationType.GatePassGross
                && hadPreviousAttempt
                && (string.Equals(snapshot.DocumentKind, GatePassDocumentKind.Collection, StringComparison.Ordinal)
                    || configuration.Retry.ReconcileAfterAmbiguousFailure),
            Snapshot = snapshot,
            PreparationError = preparationError
        };
    }

    private async Task<string?> EnsureTarePayloadAsync(
        ErpSyncOutbox tare,
        GatePassConfiguration configuration,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var gross = await _outboxRepository.GetGatePassJobAsync(tare.WeighTransactionId, ErpSyncOperationType.GatePassGross, cancellationToken);
        if (gross is not { Status: ErpSyncStatus.Succeeded } || string.IsNullOrWhiteSpace(gross.ExternalRecordId))
            return GatePassJobPayloads.WaitingForGross;

        // Always rebuilt from the job's own snapshot and the gross's record, so the tare can only reach that record.
        var payload = GatePassJobPayloads.BuildTarePayload(tare, gross.ExternalRecordId, configuration);
        if (!string.Equals(payload, tare.PayloadSnapshot, StringComparison.Ordinal))
            tare.SetGatePassPayload(payload, null, null, now);

        return payload;
    }

    // ------------------------------------------------------------------ phase 2: HTTP only

    public async Task<GatePassAttemptResult> ExecuteAsync(GatePassSendWork work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (work.PreparationError is not null)
        {
            return new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.Failed,
                ErrorType = "Configuration",
                Message = work.PreparationError
            };
        }

        var body = work.Body;
        if (work.ReconcileFirst)
        {
            var (stop, rewritten) = await ReconcileAsync(work, cancellationToken);
            if (stop is not null)
                return stop;

            body = rewritten ?? body;
        }

        var response = await _apiClient.SendAsync(
            new GatePassHttpRequest
            {
                Method = work.Method,
                Url = work.Url,
                Body = body,
                ApiKey = work.ApiKey,
                // A correlation id only: the guide does not document an Idempotency-Key header, so nothing relies on it.
                IdempotencyKey = work.IdempotencyKey,
                TimeoutSeconds = work.TimeoutSeconds
            },
            cancellationToken);

        var outcome = Classify(response, work.Configuration, work.Operation, work.RecordNumberResponsePath);
        outcome.SentBody = body;
        return outcome;
    }

    /// <summary>
    /// Before a gross is repeated, ask the ERP what it holds for this Gate Pass. Returns a result that stops the send (retry
    /// later, or a person must decide), or null when it is safe to send. May also rewrite the body so it targets the one
    /// weight record the ERP already held when the job was queued.
    /// <para>
    /// Collection: the guide only reuses an untouched DRAFT record for a gate-pass-only POST, so a repeat after an unseen success
    /// could create a SECOND weight record. Therefore: no record at the ERP -> safe; the record the ERP already held at lookup time
    /// -> the repeat names it (<c>weight_record_no</c>, documented as "existing record to (re)weigh", so it cannot create another
    /// one); any other record -> Needs Review (it may be this job's own lost attempt, and only a person can compare the weight).
    /// </para>
    /// </summary>
    private async Task<(GatePassAttemptResult? Stop, string? RewrittenBody)> ReconcileAsync(
        GatePassSendWork work,
        CancellationToken cancellationToken)
    {
        var configuration = work.Configuration;
        var lookupParameters = string.IsNullOrWhiteSpace(configuration.LookupGatePassParameter)
            ? (configuration.LookupVehicleParameter, work.VehicleNumber)
            : (configuration.LookupGatePassParameter, work.GatePassNumber);
        var lookup = await _apiClient.SendAsync(
            new GatePassHttpRequest
            {
                Method = configuration.Endpoints.Lookup.Method,
                Url = GatePassRequestBuilder.BuildUrl(work.BaseUrl, configuration.Endpoints.Lookup, lookupParameters),
                ApiKey = work.ApiKey,
                TimeoutSeconds = work.TimeoutSeconds
            },
            cancellationToken);

        if (lookup.IsTransportFailure || lookup.StatusCode is 408 or 429 or >= 500)
        {
            return (new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.Retry,
                StatusCode = lookup.StatusCode,
                ErrorType = "Reconcile",
                Message = "The ERP could not confirm whether the earlier attempt arrived. The weight will not be sent again until it can."
            }, null);
        }

        if (!TryParse(lookup.Body, out var document) || !lookup.IsSuccessStatus)
        {
            return (NeedsReview(lookup,
                $"An earlier attempt may already have reached the ERP, but the ERP does not show Gate Pass {work.GatePassNumber} " +
                $"as open any more (HTTP {lookup.StatusCode}). Check the Gate Pass in the ERP: use Retry if no weight is recorded there, " +
                "or Confirm record if it is."), null);
        }

        using (document)
        {
            var candidates = GatePassMappingEngine.ReadCandidates(document.RootElement, work.Configuration, work.VehicleNumber);
            var match = candidates.FirstOrDefault(x => string.Equals(x.GatePassNumber, work.GatePassNumber, StringComparison.Ordinal));
            if (match is null)
            {
                return (NeedsReview(lookup,
                    $"An earlier attempt may have reached the ERP, but Gate Pass {work.GatePassNumber} is not in its answer now. " +
                    "Check it in the ERP, then Retry or Confirm record."), null);
            }

            var record = match.ErpRecordNumber;
            if (string.IsNullOrWhiteSpace(record))
                return (null, null);   // nothing recorded at the ERP: a gate-pass POST cannot create a duplicate

            var isCollection = string.Equals(work.DocumentKind, GatePassDocumentKind.Collection, StringComparison.Ordinal);
            if (isCollection && string.Equals(record, work.Snapshot.LookupErpRecordNumber, StringComparison.Ordinal))
            {
                // The record the ERP already held when the weighing started: repeat the gross against exactly that record.
                var map = work.Configuration.PostMappingFor(work.DocumentKind);
                if (string.IsNullOrWhiteSpace(map.GrossRecordField))
                {
                    return (NeedsReview(lookup,
                        $"The ERP holds weight record {record} for Gate Pass {work.GatePassNumber}, but the gross record field is not " +
                        "configured, so the repeat cannot be aimed at it. A Super Admin must set it, or Confirm record after checking the ERP."), null);
                }

                var body = GatePassMappingEngine.BuildGrossPayload(
                    work.Configuration, work.DocumentKind, work.Snapshot.GatePassNumber, work.Snapshot.WeightKg, record, work.Snapshot.WeighedAtLocal);
                return (null, body);
            }

            return (NeedsReview(lookup,
                $"The ERP now holds record {record} for Gate Pass {work.GatePassNumber}" +
                (isCollection ? " that this weighing did not know about; it may be the weight of an earlier attempt whose answer was lost." : ".") +
                " The weight was NOT sent again, so no duplicate record can appear. Compare the weight in the ERP, then Confirm record " +
                "(it is there) or Retry (it is not)."), null);
        }
    }

    private static GatePassAttemptResult NeedsReview(GatePassHttpResponse lookup, string message) => new()
    {
        Kind = GatePassAttemptKind.NeedsReview,
        StatusCode = lookup.StatusCode,
        ErrorType = "Reconcile",
        ResponseSnapshot = Snapshot(lookup.Body),
        Message = message
    };

    public static GatePassAttemptResult Classify(
        GatePassHttpResponse response,
        GatePassConfiguration configuration,
        ErpSyncOperationType operation,
        string recordNumberPath)
    {
        var elapsed = response.Elapsed;
        var snapshot = Snapshot(response.Body);

        if (response.IsTransportFailure)
        {
            return new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.Retry,
                ErrorType = response.ErrorType ?? "Network",
                Message = $"ERP not reachable: {response.ErrorMessage ?? response.ErrorType ?? "no response"}.",
                Elapsed = elapsed
            };
        }

        var status = response.StatusCode!.Value;
        string? code = null;
        string? erpMessage = null;
        var bodyFailed = false;
        string? record = null;

        if (TryParse(response.Body, out var document))
        {
            using (document)
            {
                var root = document.RootElement;
                (code, erpMessage) = GatePassMappingEngine.ReadError(root, configuration);
                bodyFailed = GatePassMappingEngine.BodyReportsFailure(root, configuration);
                record = GatePassMappingEngine.ReadRecordNumber(root, recordNumberPath);
            }
        }

        if (response.IsSuccessStatus && !bodyFailed)
        {
            if (operation == ErpSyncOperationType.GatePassGross && string.IsNullOrWhiteSpace(record))
            {
                return new GatePassAttemptResult
                {
                    Kind = GatePassAttemptKind.NeedsReview,
                    StatusCode = status,
                    ResponseSnapshot = snapshot,
                    ErrorType = "MissingRecord",
                    Message = "The ERP accepted the gross weight but did not return an ERP record number " +
                              $"(expected at '{recordNumberPath}'). Find the record in the ERP, then use Confirm record.",
                    Elapsed = elapsed
                };
            }

            return new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.Delivered,
                StatusCode = status,
                ResponseSnapshot = snapshot,
                RecordNumber = record,
                Message = "Delivered.",
                Elapsed = elapsed
            };
        }

        var detail = string.IsNullOrWhiteSpace(erpMessage) ? string.Empty : $" ERP: {erpMessage}";
        var effectiveStatus = response.IsSuccessStatus ? 422 : status;

        if (effectiveStatus is 408 or 429 or >= 500)
        {
            return new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.Retry,
                StatusCode = status,
                ResponseSnapshot = snapshot,
                ErrorType = "HttpStatus",
                RetryAfter = response.RetryAfter,
                Message = $"The ERP is not available right now (HTTP {status}).{detail}",
                Elapsed = elapsed
            };
        }

        if (effectiveStatus == 409 && code is not null &&
            configuration.Responses.BusyCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
        {
            return new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.RetryBusy,
                StatusCode = status,
                ResponseSnapshot = snapshot,
                ErrorType = "Busy",
                RetryAfter = response.RetryAfter,
                Message = $"The ERP is busy (HTTP 409).{detail}",
                Elapsed = elapsed
            };
        }

        var businessState = code is not null &&
            (configuration.Responses.InvalidStateCodes.Contains(code, StringComparer.OrdinalIgnoreCase) ||
             configuration.Responses.MultipleRecordsCodes.Contains(code, StringComparer.OrdinalIgnoreCase));

        if (effectiveStatus == 409 || businessState)
        {
            return new GatePassAttemptResult
            {
                Kind = GatePassAttemptKind.NeedsReview,
                StatusCode = status,
                ResponseSnapshot = snapshot,
                ErrorType = code ?? "Conflict",
                Message = $"The ERP refused the weight because of the state of the Gate Pass or record " +
                          $"({code ?? "conflict"}, HTTP {status}).{detail} It is not retried automatically.",
                Elapsed = elapsed
            };
        }

        var reason = effectiveStatus switch
        {
            401 or 403 => $"The ERP rejected the API key (HTTP {status}).{detail} Correct it in the ERP settings, then Retry.",
            404 => $"The ERP endpoint or record was not found (HTTP 404).{detail} Check the endpoint settings, then Retry.",
            _ => $"The ERP rejected the weight (HTTP {status}).{detail}"
        };

        return new GatePassAttemptResult
        {
            Kind = GatePassAttemptKind.Failed,
            StatusCode = status,
            ResponseSnapshot = snapshot,
            ErrorType = "HttpStatus",
            Message = reason,
            Elapsed = elapsed
        };
    }

    // ------------------------------------------------------------------ phase 3: record the outcome

    public async Task CompleteAsync(GatePassSendWork work, GatePassAttemptResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(result);

        // The transaction row can change under us (an operator saving the second weight at the same moment the gross is
        // recorded). Re-read both rows and record the outcome again; the ERP answer itself is never lost.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CompleteOnceAsync(work, result, cancellationToken);
                return;
            }
            catch (Exception ex) when (IsConcurrencyConflict(ex) && attempt < 5)
            {
                _unitOfWork.ClearChanges();
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), cancellationToken);
            }
        }
    }

    private async Task CompleteOnceAsync(GatePassSendWork work, GatePassAttemptResult result, CancellationToken cancellationToken)
    {
        _unitOfWork.ClearChanges();
        var job = await _outboxRepository.GetByIdForUpdateAsync(work.OutboxId, cancellationToken);
        if (job is null || job.Status != ErpSyncStatus.Processing)
            return;

        var now = _dateTimeProvider.UtcNow;
        var kind = result.Kind;
        var message = result.Message;

        if (kind == GatePassAttemptKind.Delivered)
        {
            var recorded = await TryLinkRecordAsync(job, result.RecordNumber, cancellationToken);
            if (recorded is not null)
            {
                kind = GatePassAttemptKind.NeedsReview;
                message = recorded;
            }
        }

        switch (kind)
        {
            case GatePassAttemptKind.Delivered:
                job.MarkSucceeded(result.StatusCode, result.ResponseSnapshot, result.RecordNumber, now);
                break;

            case GatePassAttemptKind.NeedsReview:
                job.MarkNeedsReview(result.StatusCode, message, result.ResponseSnapshot, now);
                break;

            case GatePassAttemptKind.Failed:
                job.MarkFailed(result.StatusCode, message, result.ResponseSnapshot, now);
                if (job.Status == ErpSyncStatus.Failed)
                    job.MarkPermanentlyFailed(message, now);
                break;

            default: // Retry / RetryBusy
                job.MarkFailed(result.StatusCode, message, result.ResponseSnapshot, now);
                if (job.Status == ErpSyncStatus.Failed)
                    job.ScheduleRetry(NextDelay(job, work.Configuration, kind == GatePassAttemptKind.RetryBusy, result.RetryAfter), now);
                break;
        }

        var delivered = kind == GatePassAttemptKind.Delivered;
        await _historyRepository.AddAsync(
            ErpSyncAttemptHistory.Create(
                job.Id,
                work.AttemptNumber,
                work.StartedAt,
                now,
                ErpJsonHelper.MaskSecretsInJson(result.SentBody ?? work.Body),
                result.ResponseSnapshot,
                result.StatusCode,
                delivered,
                delivered ? null : result.ErrorType ?? kind.ToString(),
                delivered ? null : message,
                now),
            cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// A delivered gross links its transaction to the ERP record. A transaction that is already linked to a different record
    /// is never re-linked: the item goes to review instead. Returns the review reason, or null when linked.
    /// </summary>
    private async Task<string?> TryLinkRecordAsync(ErpSyncOutbox job, string? record, CancellationToken cancellationToken)
    {
        if (job.OperationType != ErpSyncOperationType.GatePassGross || string.IsNullOrWhiteSpace(record))
            return null;

        var transaction = await _transactionRepository.GetByIdAsync(job.WeighTransactionId, cancellationToken);
        if (transaction is null)
            return "The local transaction for this ERP job was not found.";

        try
        {
            transaction.SetErpRecordNumber(record);
            return null;
        }
        catch (InvalidOperationException)
        {
            return $"The ERP returned record {record}, but this transaction is already linked to record {transaction.ErpRecordNumber}. " +
                   "Nothing was changed. Check both records in the ERP.";
        }
    }

    public static TimeSpan NextDelay(ErpSyncOutbox job, GatePassConfiguration configuration, bool busy, TimeSpan? retryAfter)
    {
        var retry = configuration.Retry;
        var attempt = Math.Max(1, job.AttemptCount);
        var baseSeconds = busy ? retry.BusyBaseDelaySeconds : retry.BaseDelaySeconds;
        var maxSeconds = busy ? retry.BusyMaxDelaySeconds : retry.MaxDelaySeconds;

        var seconds = Math.Min((double)maxSeconds, baseSeconds * Math.Pow(2, Math.Min(attempt - 1, 20)));
        var delay = TimeSpan.FromSeconds(seconds);

        if (retryAfter is TimeSpan wait && wait > delay)
            delay = wait > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : wait;

        return delay;
    }

    private static string? Snapshot(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        var trimmed = body.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
        {
            // Not JSON (Odoo answers an invalid key with a plain HTML page): keep a short readable excerpt for the monitor.
            var excerpt = Regex.Replace(trimmed, "<[^>]+>", " ");
            excerpt = Regex.Replace(excerpt, "\\s+", " ").Trim();
            return "Non-JSON answer: " + (excerpt.Length <= 300 ? excerpt : excerpt[..300]);
        }

        var masked = ErpJsonHelper.MaskSecretsInJson(body);
        return masked.Length <= ResponseSnapshotLimit ? masked : masked[..ResponseSnapshotLimit];
    }

    private static bool TryParse(string? body, out JsonDocument document)
    {
        document = default!;
        if (string.IsNullOrWhiteSpace(body))
            return false;

        try
        {
            document = JsonDocument.Parse(body);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsConcurrencyConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.GetType().Name == "DbUpdateConcurrencyException")
                return true;
        }

        return false;
    }
}
