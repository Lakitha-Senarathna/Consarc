using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpSyncQueueService : IErpSyncQueueService
{
    private const int EmbeddedSuperAdminRoleId = -1;
    private const int SuperAdminRoleId = 1;
    private const int AdminRoleId = 2;
    private const int OperatorRoleId = 4;
    private const int MaxBulkRetryCount = 200;
    private const string ConcurrencyRetryMessage =
        "This ERP item was just updated by the background sync. The latest state was reloaded; please try again.";

    private readonly IErpSyncOutboxRepository _outboxRepository;
    private readonly IErpSyncAttemptHistoryRepository _attemptHistoryRepository;
    private readonly IErpIntegrationProfileRepository _profileRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ErpTransactionPayloadBuilder _payloadBuilder;
    private readonly ISecretProtector _secretProtector;

    public ErpSyncQueueService(
        IErpSyncOutboxRepository outboxRepository,
        IErpSyncAttemptHistoryRepository attemptHistoryRepository,
        IErpIntegrationProfileRepository profileRepository,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        IDateTimeProvider dateTimeProvider,
        ErpTransactionPayloadBuilder payloadBuilder,
        ISecretProtector secretProtector)
    {
        _outboxRepository = outboxRepository;
        _attemptHistoryRepository = attemptHistoryRepository;
        _profileRepository = profileRepository;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _dateTimeProvider = dateTimeProvider;
        _payloadBuilder = payloadBuilder;
        _secretProtector = secretProtector;
    }

    public async Task<Result<PagedResult<ErpSyncQueueItemDto>>> SearchAsync(
        ErpSyncQueueFilter filter,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdminOrSuperAdmin())
            return Result<PagedResult<ErpSyncQueueItemDto>>.Failure("Only Admin and Super Admin users can view ERP sync items.");

        return Result<PagedResult<ErpSyncQueueItemDto>>.Success(
            await _outboxRepository.SearchAsync(filter, cancellationToken));
    }

    public async Task<Result<PagedResult<ErpOperationalQueueItemDto>>> SearchOperationalAsync(
        int pageNumber = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        if (!IsOperationalUser())
            return Result<PagedResult<ErpOperationalQueueItemDto>>.Failure("User is not authorized to view ERP delivery status.");

        return Result<PagedResult<ErpOperationalQueueItemDto>>.Success(
            await _outboxRepository.SearchOperationalAsync(pageNumber, pageSize, cancellationToken));
    }

    public async Task<Result<ErpSyncQueueDetailDto>> GetDetailAsync(
        long id,
        CancellationToken cancellationToken = default)
    {
        if (!IsAdminOrSuperAdmin())
            return Result<ErpSyncQueueDetailDto>.Failure("Only Admin and Super Admin users can view ERP sync items.");

        var entity = await _outboxRepository.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return Result<ErpSyncQueueDetailDto>.Failure("ERP sync item was not found.");

        var attempts = await _attemptHistoryRepository.GetByOutboxIdAsync(id, cancellationToken);
        return Result<ErpSyncQueueDetailDto>.Success(ToDetailDto(entity, attempts.Select(ToAttemptDto).ToList()));
    }

    public async Task<Result> RetryAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!IsOperationalUser())
            return Result.Failure("User is not authorized to retry ERP sync items.");

        // The window/page context can still track an older copy of this row (the background worker changes it
        // meanwhile). Drop tracked state so the row and its RowVersion are re-read from the database for this operation.
        _unitOfWork.ClearChanges();
        var entity = await _outboxRepository.GetByIdForUpdateAsync(id, cancellationToken);
        if (entity is null)
            return Result.Failure("ERP sync item was not found.");

        // A row whose payload was never generated (invalid ERP configuration) must be regenerated, never resent.
        if (ErpOutboxPayloads.IsPayloadNotGenerated(entity.PayloadSnapshot))
            return Result.Failure(ErpOutboxPayloads.RegenerateRequiredMessage);

        try
        {
            entity.QueueManualRetry(_dateTimeProvider.UtcNow);
            await AddAuditAsync("ERP_SYNC_MANUAL_RETRY", $"Queued ERP sync item {entity.Id} for manual retry.", entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure(ex.Message);
        }
        catch (Exception ex) when (IsConcurrencyConflict(ex))
        {
            _unitOfWork.ClearChanges();
            return Result.Failure(ConcurrencyRetryMessage);
        }
    }

    public async Task<Result<ErpQueueAttentionDto>> GetAttentionAsync(CancellationToken cancellationToken = default)
    {
        if (!IsOperationalUser())
            return Result<ErpQueueAttentionDto>.Failure("User is not authorized to view ERP delivery status.");

        var staleCutoff = _dateTimeProvider.UtcNow - ErpQueueAttentionDto.StaleProcessingAfter;
        return Result<ErpQueueAttentionDto>.Success(
            await _outboxRepository.GetAttentionCountsAsync(staleCutoff, cancellationToken));
    }

    public async Task<Result<int>> RetryAllEligibleAsync(CancellationToken cancellationToken = default)
    {
        if (!IsOperationalUser())
            return Result<int>.Failure("User is not authorized to retry ERP sync items.");

        _unitOfWork.ClearChanges();
        var candidates = await _outboxRepository.GetRetryEligibleForUpdateAsync(MaxBulkRetryCount, cancellationToken);
        var now = _dateTimeProvider.UtcNow;
        var requeued = 0;

        foreach (var entity in candidates)
        {
            if (ErpOutboxPayloads.IsPayloadNotGenerated(entity.PayloadSnapshot))
                continue; // needs Regenerate after the ERP configuration is fixed; never requeued as-is

            try
            {
                // Same domain rule as the single Retry: Processing, Succeeded and Cancelled rows are refused.
                entity.QueueManualRetry(now);
                requeued++;
            }
            catch (InvalidOperationException)
            {
                // Not eligible any more (the worker may have claimed it); leave it untouched.
            }
        }

        if (requeued == 0)
            return Result<int>.Success(0);

        var user = _userContext.GetCurrentUser();
        await _auditTrailRepository.AddAsync(
            new Domain.Entities.AuditTrail(
                user.IsAuthenticated && user.UserId > 0 ? user.UserId : null,
                "ERP_SYNC_BULK_RETRY",
                $"Queued {requeued} ERP sync items for manual retry.",
                null,
                $"Requeued={requeued}"),
            cancellationToken);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsConcurrencyConflict(ex))
        {
            // The worker claimed a row between the read and the save: nothing was requeued; reload on the next attempt.
            _unitOfWork.ClearChanges();
            return Result<int>.Failure(ConcurrencyRetryMessage);
        }

        return Result<int>.Success(requeued);
    }

    public async Task<Result> CancelAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!IsAdminOrSuperAdmin())
            return Result.Failure("Only Admin and Super Admin users can cancel ERP sync items.");

        _unitOfWork.ClearChanges();
        var entity = await _outboxRepository.GetByIdForUpdateAsync(id, cancellationToken);
        if (entity is null)
            return Result.Failure("ERP sync item was not found.");

        try
        {
            entity.Cancel(_dateTimeProvider.UtcNow);
            await AddAuditAsync("ERP_SYNC_CANCEL", $"Cancelled ERP sync item {entity.Id}.", entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure(ex.Message);
        }
    }

    public async Task<Result> RegenerateAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!IsSuperAdmin())
            return Result.Failure("Only Super Admin users can regenerate ERP payloads.");

        _unitOfWork.ClearChanges();
        var entity = await _outboxRepository.GetByIdForUpdateAsync(id, cancellationToken);
        if (entity is null)
            return Result.Failure("ERP sync item was not found.");

        // Gate Pass items belong to the Gate Pass settings, not to a legacy profile: they have their own rebuild action.
        if (entity.ErpIntegrationProfileId is not int profileId)
            return Result.Failure("Gate Pass ERP items are rebuilt with 'Rebuild with current mapping'.");

        var profile = await _profileRepository.GetByIdAsync(profileId, cancellationToken);
        if (profile is null)
            return Result.Failure("The original ERP profile was not found.");

        try
        {
            var rebuilt = RebuildPayloadFromCanonicalSnapshot(profile, entity.CanonicalTransactionSnapshotJson);
            if (!rebuilt.IsSuccess || rebuilt.Value is null)
                return Result.Failure(rebuilt.Error ?? "ERP payload could not be regenerated.");

            var payload = rebuilt.Value;
            entity.RegeneratePayload(
                payload,
                ErpOutboxService.ComputeSha256(payload),
                JsonSerializer.Serialize(ErpOutboxService.BuildProfileSnapshot(profile, _dateTimeProvider.UtcNow, _secretProtector), ErpJsonHelper.JsonOptions),
                profile.EncryptedApiKey,
                _dateTimeProvider.UtcNow);

            await AddAuditAsync("ERP_SYNC_REGENERATE", $"Regenerated ERP payload for sync item {entity.Id}.", entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException or global::System.Security.Cryptography.CryptographicException)
        {
            return Result.Failure(ex.Message);
        }
    }

    /// <summary>True when the exception (or an inner one) is EF Core's optimistic-concurrency failure.</summary>
    private static bool IsConcurrencyConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.GetType().Name == "DbUpdateConcurrencyException")
                return true;
        }

        return false;
    }

    public async Task<Result<ErpSyncQueueSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAdminOrSuperAdmin())
            return Result<ErpSyncQueueSummaryDto>.Failure("Only Admin and Super Admin users can view ERP sync items.");

        return Result<ErpSyncQueueSummaryDto>.Success(await _outboxRepository.GetSummaryAsync(cancellationToken));
    }

    private Result<string> RebuildPayloadFromCanonicalSnapshot(
        Domain.Entities.ErpIntegrationProfile profile,
        string canonicalSnapshotJson)
    {
        var snapshot = JsonSerializer.Deserialize<ErpCompletedTransactionSnapshotDto>(
            canonicalSnapshotJson,
            ErpJsonHelper.JsonOptions) ?? throw new InvalidOperationException("Canonical transaction snapshot is invalid.");

        var built = _payloadBuilder.BuildFromSnapshot(profile, snapshot);
        return built.IsSuccess && built.Value is not null
            ? Result<string>.Success(built.Value.JsonPayload)
            : Result<string>.Failure(built.Error ?? "ERP payload could not be regenerated.");
    }

    private bool IsAdminOrSuperAdmin()
    {
        var user = _userContext.GetCurrentUser();
        return user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId or AdminRoleId;
    }

    private bool IsOperationalUser()
    {
        var user = _userContext.GetCurrentUser();
        return user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId or AdminRoleId or OperatorRoleId;
    }

    private bool IsSuperAdmin()
    {
        var user = _userContext.GetCurrentUser();
        return user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId;
    }

    private static ErpSyncQueueDetailDto ToDetailDto(
        Domain.Entities.ErpSyncOutbox entity,
        IReadOnlyList<ErpSyncAttemptHistoryDto> attempts)
    {
        return new ErpSyncQueueDetailDto
        {
            Id = entity.Id,
            WeighTransactionId = entity.WeighTransactionId,
            TransactionNumber = entity.TransactionNumber,
            Status = entity.Status,
            AttemptCount = entity.AttemptCount,
            MaxAttemptCount = entity.MaxRetryCount + 1,
            ManualRetryCount = entity.ManualRetryCount,
            CreatedAtUtc = entity.CreatedAtUtc,
            NextAttemptAtUtc = entity.NextAttemptAtUtc,
            LastAttemptAtUtc = entity.LastAttemptAtUtc,
            ProcessingStartedAtUtc = entity.ProcessingStartedAtUtc,
            CompletedAtUtc = entity.CompletedAtUtc,
            LastStatusCode = entity.LastStatusCode,
            LastErrorMessage = entity.LastErrorMessage,
            ExternalReference = entity.ExternalReference,
            PayloadHash = entity.PayloadHash,
            OperationType = entity.OperationType,
            GatePassNumber = entity.GatePassNumber,
            ExternalRecordId = entity.ExternalRecordId,
            ConfigVersion = entity.ConfigVersion,
            PayloadSnapshot = ErpJsonHelper.MaskSecretsInJson(entity.PayloadSnapshot),
            ProfileSnapshotJson = ErpJsonHelper.MaskSecretsInJson(entity.ProfileSnapshotJson),
            CanonicalTransactionSnapshotJson = entity.CanonicalTransactionSnapshotJson,
            LastResponseSnapshot = ErpJsonHelper.MaskSecretsInJson(entity.LastResponseSnapshot),
            Attempts = attempts
        };
    }

    private static ErpSyncAttemptHistoryDto ToAttemptDto(Domain.Entities.ErpSyncAttemptHistory entity)
    {
        return new ErpSyncAttemptHistoryDto
        {
            Id = entity.Id,
            AttemptNumber = entity.AttemptNumber,
            StartedAtUtc = entity.StartedAtUtc,
            CompletedAtUtc = entity.CompletedAtUtc,
            DurationMilliseconds = entity.DurationMilliseconds,
            StatusCode = entity.StatusCode,
            WasSuccessful = entity.WasSuccessful,
            ErrorType = entity.ErrorType,
            ErrorMessage = entity.ErrorMessage,
            ResponseSnapshot = ErpJsonHelper.MaskSecretsInJson(entity.ResponseSnapshot)
        };
    }

    private async Task AddAuditAsync(
        string actionType,
        string description,
        Domain.Entities.ErpSyncOutbox entity,
        CancellationToken cancellationToken)
    {
        var user = _userContext.GetCurrentUser();
        await _auditTrailRepository.AddAsync(
            new Domain.Entities.AuditTrail(
                user.IsAuthenticated && user.UserId > 0 ? user.UserId : null,
                actionType,
                description,
                null,
                $"OutboxId={entity.Id}; TransactionNumber={entity.TransactionNumber}; Status={entity.Status}"),
            cancellationToken);
    }
}
