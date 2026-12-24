using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>Super Admin recovery actions for Gate Pass sync jobs that stopped. Weights are never changed.</summary>
public sealed class GatePassJobAdminService
{
    private readonly IErpSyncOutboxRepository _outboxRepository;
    private readonly IWeighTransactionRepository _transactionRepository;
    private readonly IGatePassSettingsRepository _settingsRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly IDateTimeProvider _dateTimeProvider;

    public GatePassJobAdminService(
        IErpSyncOutboxRepository outboxRepository,
        IWeighTransactionRepository transactionRepository,
        IGatePassSettingsRepository settingsRepository,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        IDateTimeProvider dateTimeProvider)
    {
        _outboxRepository = outboxRepository;
        _transactionRepository = transactionRepository;
        _settingsRepository = settingsRepository;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _dateTimeProvider = dateTimeProvider;
    }

    /// <summary>
    /// A person has checked the ERP and confirms it already holds this weight under <paramref name="erpRecordNumber"/>. The job
    /// becomes Synced without sending anything.
    /// </summary>
    public async Task<Result> ConfirmDeliveredAsync(long outboxId, string erpRecordNumber, CancellationToken cancellationToken = default)
    {
        var user = _userContext.GetCurrentUser();
        if (!ErpAuthorizationPolicy.CanConfigure(user))
            return Result.Failure("Only a Super Admin can confirm an ERP record.");

        if (string.IsNullOrWhiteSpace(erpRecordNumber))
            return Result.Failure("Enter the ERP record number shown in the ERP.");

        _unitOfWork.ClearChanges();
        var job = await _outboxRepository.GetByIdForUpdateAsync(outboxId, cancellationToken);
        if (job is null || !GatePassJobPayloads.IsGatePassOperation(job.OperationType))
            return Result.Failure("That ERP sync item was not found.");

        var record = erpRecordNumber.Trim();
        try
        {
            if (job.OperationType == ErpSyncOperationType.GatePassGross)
            {
                var transaction = await _transactionRepository.GetByIdAsync(job.WeighTransactionId, cancellationToken);
                if (transaction is null)
                    return Result.Failure("The local transaction was not found.");

                transaction.SetErpRecordNumber(record);
            }

            job.ConfirmDeliveredByReview(record, _dateTimeProvider.UtcNow);
            await AuditAsync(user, "ERP_GATEPASS_CONFIRMED", $"Confirmed ERP record {record} for sync item {job.Id}.", job, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (InvalidOperationException ex)
        {
            _unitOfWork.ClearChanges();
            return Result.Failure(ex.Message);
        }
    }

    /// <summary>
    /// Rebuilds the request body of a stopped job with the CURRENT mapping (from the weights stored in the job itself) and
    /// queues it again. Used after a Super Admin has corrected the mapping.
    /// </summary>
    public async Task<Result> RebuildWithCurrentMappingAsync(long outboxId, CancellationToken cancellationToken = default)
    {
        var user = _userContext.GetCurrentUser();
        if (!ErpAuthorizationPolicy.CanConfigure(user))
            return Result.Failure("Only a Super Admin can rebuild an ERP item with the current mapping.");

        _unitOfWork.ClearChanges();
        var settings = await _settingsRepository.GetReadOnlyAsync(cancellationToken);
        var mode = GatePassSettingsService.DescribeMode(settings);
        if (!mode.IsEnabled || !mode.IsConfigured || settings is null)
            return Result.Failure(mode.ConfigurationProblem ?? "The ERP integration is not enabled and configured.");

        var job = await _outboxRepository.GetByIdForUpdateAsync(outboxId, cancellationToken);
        if (job is null || !GatePassJobPayloads.IsGatePassOperation(job.OperationType))
            return Result.Failure("That ERP sync item was not found.");

        if (job.Status is ErpSyncStatus.Succeeded or ErpSyncStatus.Processing or ErpSyncStatus.Cancelled)
            return Result.Failure("This item is delivered, being sent or cancelled and cannot be rebuilt.");

        try
        {
            var configuration = GatePassConfiguration.FromJson(settings.ConfigJson);
            var now = _dateTimeProvider.UtcNow;
            string payload;

            if (job.OperationType == ErpSyncOperationType.GatePassGross)
            {
                payload = GatePassJobPayloads.BuildGrossPayload(job, configuration);
            }
            else
            {
                var gross = await _outboxRepository.GetGatePassJobAsync(
                    job.WeighTransactionId, ErpSyncOperationType.GatePassGross, cancellationToken);
                payload = gross is { Status: ErpSyncStatus.Succeeded } && !string.IsNullOrWhiteSpace(gross.ExternalRecordId)
                    ? GatePassJobPayloads.BuildTarePayload(job, gross.ExternalRecordId, configuration)
                    : GatePassJobPayloads.WaitingForGross;
            }

            job.SetGatePassPayload(
                payload,
                settings.Version,
                new GatePassJobConfig { Version = settings.Version, Configuration = configuration }.ToJson(),
                now);
            job.QueueManualRetry(now);

            await AuditAsync(
                user, "ERP_GATEPASS_REBUILT",
                $"Rebuilt ERP sync item {job.Id} with mapping version {settings.Version} and queued it again.", job, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            _unitOfWork.ClearChanges();
            return Result.Failure(ex.Message);
        }
    }

    private Task AuditAsync(CurrentUser user, string action, string description, ErpSyncOutbox job, CancellationToken cancellationToken) =>
        _auditTrailRepository.AddAsync(
            new AuditTrail(
                user.UserId > 0 ? user.UserId : null,
                action,
                description,
                null,
                $"OutboxId={job.Id}; TransactionNumber={job.TransactionNumber}; GatePass={job.GatePassNumber}; Status={job.Status}"),
            cancellationToken);
}
