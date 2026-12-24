using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Erp;

public sealed class ErpSyncBackgroundService : BackgroundService
{
    private static readonly TimeSpan DefaultPollingInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultRecoveryTimeout = TimeSpan.FromMinutes(5);
    private const string WorkerName = nameof(ErpSyncBackgroundService);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ErpSyncBackgroundService> _logger;
    private readonly IWorkerHealthRegistry _workerHealthRegistry;

    public ErpSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<ErpSyncBackgroundService> logger,
        IWorkerHealthRegistry workerHealthRegistry)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _workerHealthRegistry = workerHealthRegistry;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("ERP sync background worker started.");
        _workerHealthRegistry.MarkStarted(WorkerName, DateTime.UtcNow);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = DefaultPollingInterval;

            try
            {
                delay = await ExecuteOnceAsync(stoppingToken);
                _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ERP sync background worker loop failed.");
                _workerHealthRegistry.MarkError(WorkerName, DateTime.UtcNow, ex);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("ERP sync background worker stopped.");
    }

    private async Task<TimeSpan> ExecuteOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var profileRepository = scope.ServiceProvider.GetRequiredService<IErpIntegrationProfileRepository>();
        var outboxRepository = scope.ServiceProvider.GetRequiredService<IErpSyncOutboxRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        var now = dateTimeProvider.UtcNow;
        var activeProfile = await profileRepository.GetActiveAsync(cancellationToken);
        var pollingInterval = activeProfile is null
            ? DefaultPollingInterval
            : TimeSpan.FromSeconds(activeProfile.WorkerPollingSeconds);
        var recoveryTimeout = activeProfile is null
            ? DefaultRecoveryTimeout
            : TimeSpan.FromMinutes(activeProfile.ProcessingRecoveryMinutes);

        await RecoverStaleProcessingAsync(outboxRepository, unitOfWork, now, recoveryTimeout, cancellationToken);
        await CleanupExpiredHistoryAsync(scope.ServiceProvider, now, cancellationToken);

        // Gate Pass jobs (Consarc): one job per pass of this single worker, so there is never more than one ERP call in flight.
        var gatePass = await RunGatePassOnceAsync(cancellationToken);
        if (gatePass.Worked)
            return TimeSpan.Zero;
        if (gatePass.Interval is TimeSpan gatePassInterval && gatePassInterval < pollingInterval)
            pollingInterval = gatePassInterval;

        if (activeProfile is null || !activeProfile.IsEnabled)
            return pollingInterval;

        var candidate = await outboxRepository.GetNextEligibleAsync(now, cancellationToken);
        if (candidate is null)
            return pollingInterval;

        if (!await IsProfileCurrentlyRunnableAsync(profileRepository, candidate.ErpIntegrationProfileId, cancellationToken))
            return pollingInterval;

        _workerHealthRegistry.MarkHeartbeat(WorkerName, now, candidate.TransactionNumber);
        candidate.MarkProcessing(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var outboxId = candidate.Id;

        await ProcessClaimedAsync(outboxId, cancellationToken);
        return TimeSpan.Zero;
    }

    /// <summary>
    /// Claim, send and record one Gate Pass job, each phase in its own scope: no DbContext or transaction is held while the
    /// HTTP call runs, and the UI's contexts are never shared with this worker.
    /// </summary>
    private async Task<(bool Worked, TimeSpan? Interval)> RunGatePassOnceAsync(CancellationToken cancellationToken)
    {
        GatePassSendWork? work;
        TimeSpan? interval;

        using (var claimScope = _scopeFactory.CreateScope())
        {
            var processor = claimScope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>();
            interval = await processor.GetPollingIntervalAsync(cancellationToken);
            if (interval is null)
                return (false, null);

            work = await processor.ClaimNextAsync(cancellationToken);
        }

        if (work is null)
            return (false, interval);

        _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow, work.GatePassNumber);

        GatePassAttemptResult result;
        using (var sendScope = _scopeFactory.CreateScope())
        {
            var processor = sendScope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>();
            result = await processor.ExecuteAsync(work, cancellationToken);
        }

        using (var completeScope = _scopeFactory.CreateScope())
        {
            var processor = completeScope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>();
            await processor.CompleteAsync(work, result, cancellationToken);
        }

        return (true, interval);
    }

    private static async Task<bool> IsProfileCurrentlyRunnableAsync(
        IErpIntegrationProfileRepository profileRepository,
        int profileId,
        CancellationToken cancellationToken)
    {
        var profile = await profileRepository.GetByIdAsync(profileId, cancellationToken);
        return profile is not null && profile.IsEnabled && profile.TransactionPostEnabled;
    }

    private static async Task<bool> IsProfileCurrentlyRunnableAsync(
        IErpIntegrationProfileRepository profileRepository,
        int? profileId,
        CancellationToken cancellationToken)
    {
        // Legacy completed-transaction rows always reference a profile; a row without one cannot be sent by this path.
        return profileId.HasValue && await IsProfileCurrentlyRunnableAsync(profileRepository, profileId.Value, cancellationToken);
    }

    private async Task ProcessClaimedAsync(long outboxId, CancellationToken cancellationToken)
    {
        ErpTransactionPostResult sendResult;
        DateTime startedAtUtc;
        string requestPayload;
        int attemptNumber;

        using (var sendScope = _scopeFactory.CreateScope())
        {
            var outboxRepository = sendScope.ServiceProvider.GetRequiredService<IErpSyncOutboxRepository>();
            var postClient = sendScope.ServiceProvider.GetRequiredService<IErpTransactionPostClient>();
            var outbox = await outboxRepository.GetByIdAsync(outboxId, cancellationToken);
            if (outbox is null)
                return;

            startedAtUtc = outbox.LastAttemptAtUtc ?? DateTime.Now;
            requestPayload = outbox.PayloadSnapshot;
            attemptNumber = outbox.AttemptCount;
            sendResult = await postClient.SendAsync(outbox, cancellationToken);
        }

        using var completeScope = _scopeFactory.CreateScope();
        var completeOutboxRepository = completeScope.ServiceProvider.GetRequiredService<IErpSyncOutboxRepository>();
        var attemptHistoryRepository = completeScope.ServiceProvider.GetRequiredService<IErpSyncAttemptHistoryRepository>();
        var unitOfWork = completeScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dateTimeProvider = completeScope.ServiceProvider.GetRequiredService<IDateTimeProvider>();
        var completedAtUtc = dateTimeProvider.UtcNow;
        var outboxForUpdate = await completeOutboxRepository.GetByIdForUpdateAsync(outboxId, cancellationToken);
        if (outboxForUpdate is null)
            return;

        var outcome = ErpDeliveryClassifier.Classify(sendResult);
        var delivered = outcome is ErpDeliveryOutcome.Succeeded or ErpDeliveryOutcome.DuplicateReconciled;
        if (delivered)
        {
            outboxForUpdate.MarkSucceeded(
                sendResult.StatusCode,
                sendResult.ResponseSnapshot,
                sendResult.ExternalRecordId,
                completedAtUtc);
        }
        else
        {
            outboxForUpdate.MarkFailed(
                sendResult.StatusCode,
                sendResult.ErrorMessage,
                sendResult.ResponseSnapshot,
                completedAtUtc);

            if (outcome == ErpDeliveryOutcome.PermanentFailure &&
                outboxForUpdate.Status == Domain.Enums.ErpSyncStatus.Failed)
            {
                // Retrying the same request cannot succeed (400/401/403/404/409/422, configuration error).
                // Stop now so it shows as failed immediately instead of after the whole retry budget.
                outboxForUpdate.MarkPermanentlyFailed(
                    ErpDeliveryClassifier.DescribePermanentFailure(sendResult),
                    completedAtUtc);
            }
            else if (outboxForUpdate.NextAttemptAtUtc is null &&
                     outboxForUpdate.Status == Domain.Enums.ErpSyncStatus.Failed)
            {
                var delay = GetRetryDelay(outboxForUpdate, sendResult);
                var retryAfter = ErpDeliveryClassifier.GetRetryAfter(sendResult);
                outboxForUpdate.ScheduleRetry(retryAfter is TimeSpan wait && wait > delay ? wait : delay, completedAtUtc);
            }
        }

        await attemptHistoryRepository.AddAsync(
            ErpSyncAttemptHistory.Create(
                outboxForUpdate.Id,
                attemptNumber,
                startedAtUtc,
                completedAtUtc,
                ErpJsonHelper.MaskSecretsInJson(requestPayload),
                sendResult.ResponseSnapshot,
                sendResult.StatusCode,
                delivered,
                sendResult.ErrorType,
                sendResult.ErrorMessage,
                completedAtUtc),
            cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static TimeSpan GetRetryDelay(ErpSyncOutbox outbox, ErpTransactionPostResult sendResult)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<ErpProfileSnapshotDto>(
                outbox.ProfileSnapshotJson,
                ErpJsonHelper.JsonOptions);

            var seconds = outbox.AttemptCount switch
            {
                1 => snapshot?.RetryDelay1Seconds ?? 60,
                2 => snapshot?.RetryDelay2Seconds ?? 300,
                3 => snapshot?.RetryDelay3Seconds ?? 900,
                _ => snapshot?.RetryDelay4Seconds ?? 1800
            };

            return TimeSpan.FromSeconds(seconds);
        }
        catch
        {
            return sendResult.ErrorType == "Configuration"
                ? TimeSpan.FromMinutes(5)
                : TimeSpan.FromMinutes(1);
        }
    }

    private static async Task RecoverStaleProcessingAsync(
        IErpSyncOutboxRepository outboxRepository,
        IUnitOfWork unitOfWork,
        DateTime utcNow,
        TimeSpan recoveryTimeout,
        CancellationToken cancellationToken)
    {
        var staleRows = await outboxRepository.GetStaleProcessingAsync(
            utcNow.Subtract(recoveryTimeout),
            cancellationToken);

        foreach (var row in staleRows)
            row.RecoverStaleProcessing(utcNow, recoveryTimeout);

        if (staleRows.Count > 0)
            await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static async Task CleanupExpiredHistoryAsync(
        IServiceProvider serviceProvider,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var repository = serviceProvider.GetRequiredService<IErpSyncAttemptHistoryRepository>();
        await repository.DeleteExpiredAsync(utcNow, cancellationToken);
    }
}
