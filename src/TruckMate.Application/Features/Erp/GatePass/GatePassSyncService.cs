using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>What the weighing code needs from the Gate Pass integration. Nothing here performs network calls.</summary>
public interface IGatePassSyncService
{
    Task<GatePassModeInfo> GetModeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// ERP delivery wording ("ERP Sync Pending", "ERP Synced", "ERP Needs Review", "ERP Sync Failed") per transaction id, from the
    /// sync queue only. Transactions without a Gate Pass job are absent. This is NOT the local transaction status.
    /// </summary>
    Task<IReadOnlyDictionary<long, string>> GetSyncStatesAsync(IReadOnlyCollection<long> transactionIds, CancellationToken cancellationToken = default);

    /// <summary>Checks a verification id against the vehicle and the user. Does not consume it.</summary>
    Result<GatePassVerification> ValidateVerification(Guid? verificationId, string vehicleNumber, int userId);

    /// <summary>Marks the verification used. Called once the First Weight is committed.</summary>
    void ConsumeVerification(Guid verificationId);

    /// <summary>Adds the gross job for a just-saved first weight to the current unit of work (the caller commits).</summary>
    Task QueueGrossAsync(WeighTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>Adds the tare job for a just-completed second weight to the current unit of work (the caller commits).</summary>
    Task QueueTareAsync(WeighTransaction transaction, CancellationToken cancellationToken = default);
}

public sealed class GatePassSyncService : IGatePassSyncService
{
    private readonly IGatePassSettingsRepository _settingsRepository;
    private readonly IErpSyncOutboxRepository _outboxRepository;
    private readonly IGatePassVerificationStore _verificationStore;
    private readonly IDateTimeProvider _dateTimeProvider;

    public GatePassSyncService(
        IGatePassSettingsRepository settingsRepository,
        IErpSyncOutboxRepository outboxRepository,
        IGatePassVerificationStore verificationStore,
        IDateTimeProvider dateTimeProvider)
    {
        _settingsRepository = settingsRepository;
        _outboxRepository = outboxRepository;
        _verificationStore = verificationStore;
        _dateTimeProvider = dateTimeProvider;
    }

    public async Task<GatePassModeInfo> GetModeAsync(CancellationToken cancellationToken = default) =>
        GatePassSettingsService.DescribeMode(await _settingsRepository.GetReadOnlyAsync(cancellationToken));

    public async Task<IReadOnlyDictionary<long, string>> GetSyncStatesAsync(
        IReadOnlyCollection<long> transactionIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<long, string>();
        if (transactionIds.Count == 0)
            return result;

        var jobs = await _outboxRepository.GetGatePassJobStatesAsync(transactionIds, cancellationToken);
        foreach (var group in jobs.GroupBy(x => x.WeighTransactionId))
            result[group.Key] = ErpSyncStateText.For(Worst(group.Select(x => x.Status)));

        return result;
    }

    /// <summary>The state a person must look at first: review, then failure, then still pending, otherwise synced.</summary>
    internal static ErpSyncStatus Worst(IEnumerable<ErpSyncStatus> statuses)
    {
        var list = statuses.ToList();
        if (list.Contains(ErpSyncStatus.NeedsReview))
            return ErpSyncStatus.NeedsReview;
        if (list.Contains(ErpSyncStatus.PermanentlyFailed))
            return ErpSyncStatus.PermanentlyFailed;
        return list.All(x => x == ErpSyncStatus.Succeeded) ? ErpSyncStatus.Succeeded : ErpSyncStatus.Pending;
    }

    public Result<GatePassVerification> ValidateVerification(Guid? verificationId, string vehicleNumber, int userId)
    {
        if (verificationId is null || verificationId == Guid.Empty)
            return Result<GatePassVerification>.Failure(
                "A verified ERP Gate Pass is required. Search for the Gate Pass of this vehicle before saving the First Weight.");

        var verification = _verificationStore.Peek(verificationId.Value);
        if (verification is null)
            return Result<GatePassVerification>.Failure(
                "The Gate Pass verification has expired or was already used. Search for the Gate Pass again.");

        var vehicle = vehicleNumber?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!string.Equals(verification.VehicleNumber, vehicle, StringComparison.Ordinal))
            return Result<GatePassVerification>.Failure(
                $"The verified Gate Pass belongs to vehicle {verification.VehicleNumber}, not {vehicle}. Search again for this vehicle.");

        if (verification.VerifiedByUserId != userId)
            return Result<GatePassVerification>.Failure(
                "The Gate Pass was verified by another user. Search for the Gate Pass again.");

        return Result<GatePassVerification>.Success(verification);
    }

    public void ConsumeVerification(Guid verificationId) => _verificationStore.TryConsume(verificationId);

    public async Task QueueGrossAsync(WeighTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        RequireGatePassTransaction(transaction);
        if (transaction.Id <= 0)
            throw new InvalidOperationException("The transaction must be saved before its ERP job is queued.");

        var (version, configuration) = await LoadConfigurationAsync(cancellationToken);
        var now = _dateTimeProvider.Now;

        var snapshot = new GatePassJobSnapshot
        {
            DocumentKind = transaction.ErpDocumentKind!,
            GatePassNumber = transaction.GatePassNumber!,
            TransactionNumber = transaction.TransactionNumber,
            VehicleNumber = transaction.VehicleNumber,
            WeightKind = "gross",
            WeightKg = transaction.FirstWeight,
            WeighedAtLocal = transaction.FirstWeightDateTimeUtc,
            LookupErpRecordNumber = transaction.ErpRecordNumber
        };

        var payload = GatePassMappingEngine.BuildGrossPayload(
            configuration, snapshot.DocumentKind, snapshot.GatePassNumber, snapshot.WeightKg,
            snapshot.LookupErpRecordNumber, snapshot.WeighedAtLocal);

        var job = ErpSyncOutbox.CreateGatePassJob(
            transaction.Id,
            transaction.TransactionNumber,
            ErpSyncOperationType.GatePassGross,
            transaction.GatePassNumber!,
            version,
            Math.Max(0, configuration.Retry.MaxAttempts - 1),
            payload,
            JsonSerializer.Serialize(snapshot, GatePassConfiguration.JsonOptions),
            new GatePassJobConfig { Version = version, Configuration = configuration }.ToJson(),
            now,
            ExternalReference(transaction, "GROSS"));

        await _outboxRepository.AddAsync(job, cancellationToken);
    }

    public async Task QueueTareAsync(WeighTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        RequireGatePassTransaction(transaction);
        if (transaction.SecondWeight is not decimal tareWeight)
            throw new InvalidOperationException("The second weight is not available.");

        // The tare uses the same mapping version as this transaction's gross, so one weighing is never split across two
        // mappings, and a disabled integration or a changed mapping can never stop the local second weight from completing.
        var gross = await _outboxRepository.GetGatePassJobAsync(transaction.Id, ErpSyncOperationType.GatePassGross, cancellationToken);
        int version;
        GatePassConfiguration configuration;
        if (gross is not null)
        {
            var grossConfig = GatePassJobConfig.FromJson(gross.ProfileSnapshotJson);
            configuration = grossConfig.Configuration;
            version = gross.ConfigVersion ?? grossConfig.Version;
        }
        else
        {
            (version, configuration) = await LoadConfigurationAsync(cancellationToken);
        }

        var now = _dateTimeProvider.Now;

        var snapshot = new GatePassJobSnapshot
        {
            DocumentKind = transaction.ErpDocumentKind!,
            GatePassNumber = transaction.GatePassNumber!,
            TransactionNumber = transaction.TransactionNumber,
            VehicleNumber = transaction.VehicleNumber,
            WeightKind = "tare",
            WeightKg = tareWeight,
            WeighedAtLocal = transaction.SecondWeightDateTimeUtc ?? now
        };

        var job = ErpSyncOutbox.CreateGatePassJob(
            transaction.Id,
            transaction.TransactionNumber,
            ErpSyncOperationType.GatePassTare,
            transaction.GatePassNumber!,
            version,
            Math.Max(0, configuration.Retry.MaxAttempts - 1),
            GatePassJobPayloads.WaitingForGross,
            JsonSerializer.Serialize(snapshot, GatePassConfiguration.JsonOptions),
            new GatePassJobConfig { Version = version, Configuration = configuration }.ToJson(),
            now,
            ExternalReference(transaction, "TARE"));

        // The payload needs the ERP record the gross returned. When the gross already delivered, build it now;
        // otherwise the sender builds it the moment the gross has succeeded (never before).
        var record = gross is { Status: ErpSyncStatus.Succeeded } ? gross.ExternalRecordId : null;
        if (!string.IsNullOrWhiteSpace(record))
            job.SetGatePassPayload(GatePassJobPayloads.BuildTarePayload(job, record, configuration), null, null, now);

        await _outboxRepository.AddAsync(job, cancellationToken);
    }

    private async Task<(int Version, GatePassConfiguration Configuration)> LoadConfigurationAsync(CancellationToken cancellationToken)
    {
        var settings = await _settingsRepository.GetReadOnlyAsync(cancellationToken);
        if (settings is null || !settings.IsEnabled)
            throw new InvalidOperationException("The ERP Gate Pass integration is not enabled.");

        var configuration = GatePassConfiguration.FromJson(settings.ConfigJson);
        var errors = GatePassConfigurationValidator.Validate(configuration);
        if (errors.Count > 0)
            throw new InvalidOperationException("The ERP configuration is not valid: " + errors[0]);

        return (settings.Version, configuration);
    }

    private static void RequireGatePassTransaction(WeighTransaction transaction)
    {
        if (!transaction.HasGatePass || !GatePassDocumentKind.IsValid(transaction.ErpDocumentKind))
            throw new InvalidOperationException("This transaction has no ERP Gate Pass.");
    }

    private static string ExternalReference(WeighTransaction transaction, string suffix)
    {
        var raw = $"TRUCKMATE-GP-{transaction.Id}-{transaction.TransactionNumber}-{suffix}";
        return raw.Length <= 100 ? raw : raw[..100];
    }
}
