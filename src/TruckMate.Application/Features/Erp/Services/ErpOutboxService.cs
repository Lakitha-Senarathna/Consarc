using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpOutboxService : IErpOutboxService
{
    private readonly IErpIntegrationProfileRepository _profileRepository;
    private readonly IErpSyncOutboxRepository _outboxRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IMaterialRepository _materialRepository;
    private readonly ErpTransactionPayloadBuilder _payloadBuilder;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ISecretProtector _secretProtector;

    public ErpOutboxService(
        IErpIntegrationProfileRepository profileRepository,
        IErpSyncOutboxRepository outboxRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        ErpTransactionPayloadBuilder payloadBuilder,
        IDateTimeProvider dateTimeProvider,
        ISecretProtector secretProtector)
    {
        _profileRepository = profileRepository;
        _outboxRepository = outboxRepository;
        _supplierRepository = supplierRepository;
        _materialRepository = materialRepository;
        _payloadBuilder = payloadBuilder;
        _dateTimeProvider = dateTimeProvider;
        _secretProtector = secretProtector;
    }

    public async Task<bool> QueueCompletedTransactionAsync(
        WeighTransaction transaction,
        WeighTransactionBagDetail bagDetail,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(bagDetail);

        if (transaction.Status != TransactionStatus.Completed)
            return false;

        var profile = await _profileRepository.GetActiveAsync(cancellationToken);
        if (profile is null || !profile.IsActive || !profile.IsEnabled || !profile.TransactionPostEnabled)
            return false;

        if (await _outboxRepository.ExistsForTransactionAsync(
            transaction.Id,
            ErpSyncOperationType.CompletedWeighTransaction,
            cancellationToken))
        {
            return false;
        }

        var supplier = await _supplierRepository.GetByIdAsync(transaction.SupplierId, cancellationToken)
            ?? throw new InvalidOperationException("Completed transaction supplier was not found.");
        var material = await _materialRepository.GetByIdAsync(transaction.MaterialId, cancellationToken)
            ?? throw new InvalidOperationException("Completed transaction material was not found.");

        var now = _dateTimeProvider.UtcNow;
        var snapshot = BuildSnapshot(transaction, bagDetail, supplier, material, now);
        var canonicalJson = JsonSerializer.Serialize(snapshot, ErpJsonHelper.JsonOptions);

        // A bad ERP configuration must never block a valid physical weighing. The canonical snapshot above is
        // independent of the mapping, so when the payload cannot be generated the row is still queued, flagged
        // PermanentlyFailed with a placeholder body (never sent), and a Super Admin can fix the configuration and
        // Regenerate it later. There is deliberately no fallback to NetWeight (or the canonical JSON) as the body.
        string payload;
        string? configurationError = null;
        try
        {
            var payloadResult = _payloadBuilder.BuildFromSnapshot(profile, snapshot);
            if (payloadResult.IsSuccess && payloadResult.Value is not null)
            {
                payload = payloadResult.Value.JsonPayload;
            }
            else
            {
                payload = ErpOutboxPayloads.PayloadNotGenerated;
                configurationError = $"{ErpOutboxPayloads.ConfigurationErrorPrefix} {payloadResult.Error}";
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            payload = ErpOutboxPayloads.PayloadNotGenerated;
            configurationError = $"{ErpOutboxPayloads.ConfigurationErrorPrefix} the stored transaction mapping is not valid JSON.";
        }

        ErpProfileSnapshotDto profileSnapshot;
        try
        {
            profileSnapshot = BuildProfileSnapshot(profile, now, _secretProtector);
        }
        catch (CryptographicException)
        {
            // The protected copy of custom headers could not be created (DPAPI). Keep the weighing; flag the row.
            profileSnapshot = BuildProfileSnapshot(profile, now, secretProtector: null);
            configurationError ??= $"{ErpOutboxPayloads.ConfigurationErrorPrefix} protected ERP headers could not be stored.";
        }

        var profileSnapshotJson = JsonSerializer.Serialize(profileSnapshot, ErpJsonHelper.JsonOptions);
        var hash = ComputeSha256(payload);

        var outbox = new ErpSyncOutbox(
            transaction.Id,
            transaction.TransactionNumber,
            profile.Id,
            ErpSyncOperationType.CompletedWeighTransaction,
            profile.MaxRetryCount,
            payload,
            hash,
            canonicalJson,
            profileSnapshotJson,
            profile.EncryptedApiKey,
            now,
            BuildExternalReference(transaction));

        if (configurationError is not null)
        {
            outbox.MarkPermanentlyFailed(
                configurationError.Length <= 500 ? configurationError : configurationError[..500],
                now);
        }

        await _outboxRepository.AddAsync(outbox, cancellationToken);
        return true;
    }

    internal static ErpProfileSnapshotDto BuildProfileSnapshot(
        ErpIntegrationProfile profile,
        DateTime snapshotAtUtc,
        ISecretProtector? secretProtector)
    {

        // Masking is display-only. The worker needs the real header values, so they travel in the snapshot
        // protected with the same DPAPI protector as the API key, never as plain text.
        string? encryptedHeaders = null;
        try
        {
            var normalizedHeaders = ErpJsonHelper.NormalizeObjectJson(profile.TransactionHeadersJson);
            if (secretProtector is not null && ErpJsonHelper.ParseStringMap(normalizedHeaders).Count > 0)
                encryptedHeaders = secretProtector.Protect(normalizedHeaders);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Invalid headers JSON is rejected when the profile is saved; legacy bad values simply send no headers.
        }

        return new ErpProfileSnapshotDto
        {
            ProfileId = profile.Id,
            ProfileName = profile.Name,
            IsEnabled = profile.IsEnabled,
            IsActive = profile.IsActive,
            TransactionPostEnabled = profile.TransactionPostEnabled,
            TransactionPostEndpoint = profile.TransactionPostEndpoint,
            TransactionHttpMethod = profile.TransactionHttpMethod,
            ContentType = profile.ContentType,
            ApiKeyHeaderName = profile.ApiKeyHeaderName,
            RequestTimeoutSeconds = profile.RequestTimeoutSeconds,
            WorkerPollingSeconds = profile.WorkerPollingSeconds,
            ProcessingRecoveryMinutes = profile.ProcessingRecoveryMinutes,
            MaxRetryCount = profile.MaxRetryCount,
            RetryDelay1Seconds = profile.RetryDelay1Seconds,
            RetryDelay2Seconds = profile.RetryDelay2Seconds,
            RetryDelay3Seconds = profile.RetryDelay3Seconds,
            RetryDelay4Seconds = profile.RetryDelay4Seconds,
            TransactionHeadersJson = ErpJsonHelper.MaskSecretsInJson(profile.TransactionHeadersJson),
            EncryptedTransactionHeadersJson = encryptedHeaders,
            TransactionRequestMappingJson = profile.TransactionRequestMappingJson,
            OutboundDateTimeFormat = profile.OutboundDateTimeFormat,
            OptionalFieldBehavior = profile.OptionalFieldBehavior,
            SnapshotCreatedAtUtc = snapshotAtUtc
        };
    }

    internal static string ComputeSha256(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }

    private static ErpCompletedTransactionSnapshotDto BuildSnapshot(
        WeighTransaction transaction,
        WeighTransactionBagDetail bagDetail,
        Supplier supplier,
        Material material,
        DateTime snapshotAtUtc)
    {
        return new ErpCompletedTransactionSnapshotDto
        {
            WeighTransactionId = transaction.Id,
            TransactionNumber = transaction.TransactionNumber,
            VehicleNumber = transaction.VehicleNumber,
            SupplierId = supplier.Id,
            SupplierCode = supplier.Code,
            SupplierName = transaction.SupplierNameSnapshot ?? supplier.Name,
            MaterialId = material.Id,
            MaterialCode = material.Code,
            MaterialName = transaction.MaterialNameSnapshot ?? material.Name,
            FirstWeight = transaction.FirstWeight,
            FirstWeightTimestampUtc = transaction.FirstWeightDateTimeUtc,
            SecondWeight = transaction.SecondWeight,
            SecondWeightTimestampUtc = transaction.SecondWeightDateTimeUtc,
            NetWeight = transaction.NetWeight ?? 0m,
            PurchaseOrderNumber = transaction.PurchaseOrderNumber,
            BagCount = bagDetail.BagCount,
            BagId = bagDetail.BagId,
            BagCodeSnapshot = bagDetail.BagCodeSnapshot,
            BagNameSnapshot = bagDetail.BagNameSnapshot,
            BagUnitWeightGrams = bagDetail.BagUnitWeightGrams,
            BagUnitWeightKilograms = bagDetail.BagUnitWeightKilograms,
            BagDeductionKilograms = bagDetail.BagDeductionKilograms,
            ScaleNetWeightKilograms = bagDetail.ScaleNetWeightKilograms,
            FinalNetWeightKilograms = bagDetail.FinalNetWeightKilograms,
            TotalBagDeductionKilograms = bagDetail.BagDeductionKilograms,
            NetAfterBagDeductionKilograms = bagDetail.NetAfterBagDeductionKilograms,
            QualityDeductionMode = bagDetail.QualityDeductionMode.ToString(),
            QualityDeductionPercentage = bagDetail.QualityDeductionPercentage,
            QualityDeductionQuantityKilograms = bagDetail.QualityDeductionQuantityKilograms,
            QualityDeductionKilograms = bagDetail.QualityDeductionKilograms,
            BagLines = transaction.BagLines.Select(x => new ErpBagLineSnapshotDto(
                x.BagCodeSnapshot, x.BagNameSnapshot, x.Count,
                x.BagUnitWeightGrams, x.BagUnitWeightKilograms, x.DeductionKilograms)).ToArray(),
            CompletedAtUtc = transaction.SecondWeightDateTimeUtc,
            CompletedByUserId = transaction.OperatorId,
            SnapshotCreatedAtUtc = snapshotAtUtc
        };
    }

    private static string BuildExternalReference(WeighTransaction transaction)
    {
        var raw = $"TRUCKMATE-{transaction.Id}-{transaction.TransactionNumber}";
        return raw.Length <= 100 ? raw : raw[..100];
    }
}
