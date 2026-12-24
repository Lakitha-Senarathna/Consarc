using System.Diagnostics;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpMasterDataSyncService : IErpMasterDataSyncService
{
    private const int MaxRecords = 10_000;
    private const int CodeMaxLength = 50;
    private const int NameMaxLength = 200;
    private const int ExternalIdMaxLength = 100;
    private const int MaterialTypeMaxLength = 100;

    private readonly IErpMasterDataClient _client;
    private readonly IErpIntegrationProfileRepository _profileRepository;
    private readonly IErpMasterDataSyncRunRepository _syncRunRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IMaterialRepository _materialRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ErpInboundPreviewParser _previewParser;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly IMasterDataLookupCache? _masterDataCache;

    public ErpMasterDataSyncService(
        IErpMasterDataClient client,
        IErpIntegrationProfileRepository profileRepository,
        IErpMasterDataSyncRunRepository syncRunRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        IDateTimeProvider dateTimeProvider,
        ErpInboundPreviewParser previewParser,
        IExceptionLogger exceptionLogger,
        IMasterDataLookupCache? masterDataCache = null)
    {
        _client = client;
        _profileRepository = profileRepository;
        _syncRunRepository = syncRunRepository;
        _supplierRepository = supplierRepository;
        _materialRepository = materialRepository;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _dateTimeProvider = dateTimeProvider;
        _previewParser = previewParser;
        _exceptionLogger = exceptionLogger;
        _masterDataCache = masterDataCache;
    }

    public async Task<Result<ErpMasterDataPreviewResultDto>> PreviewAsync(
        ErpMasterDataType masterDataType,
        CancellationToken cancellationToken = default)
    {
        var auth = EnsureAdminOrSuperAdmin();
        if (!auth.IsSuccess)
            return Result<ErpMasterDataPreviewResultDto>.Failure(auth.Error!);

        var profile = await _profileRepository.GetActiveAsync(cancellationToken);
        if (profile is null)
            return Result<ErpMasterDataPreviewResultDto>.Failure("No active ERP integration profile is configured.");

        if (!profile.IsEnabled)
            return Result<ErpMasterDataPreviewResultDto>.Failure("ERP integration is disabled.");

        var endpointCheck = ValidateEndpoint(profile, masterDataType);
        if (!endpointCheck.IsSuccess)
            return Result<ErpMasterDataPreviewResultDto>.Failure(endpointCheck.Error!);

        var run = ErpMasterDataSyncRun.Start(
            masterDataType,
            profile.Id,
            GetCurrentUserId(),
            GetCurrentUsername(),
            GetEndpointSnapshot(profile, masterDataType),
            GetMappingSnapshot(profile, masterDataType),
            _dateTimeProvider.UtcNow);

        await _syncRunRepository.AddAsync(run, cancellationToken);
        await _auditTrailRepository.AddAsync(new AuditTrail(
            GetCurrentUserIdAsNullable(),
            $"{masterDataType}ErpPreviewStarted",
            $"{masterDataType} ERP preview started.",
            null,
            null),
            cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var fetch = masterDataType == ErpMasterDataType.Supplier
                ? await _client.FetchSuppliersAsync(profile.Id, cancellationToken)
                : await _client.FetchMaterialsAsync(profile.Id, cancellationToken);

            if (!fetch.IsSuccess || fetch.Value is null)
            {
                run.MarkFailed(fetch.Error ?? "ERP fetch failed.", stopwatch.ElapsedMilliseconds, _dateTimeProvider.UtcNow);
                await _auditTrailRepository.AddAsync(new AuditTrail(
                    GetCurrentUserIdAsNullable(),
                    $"{masterDataType}ErpPreviewFailed",
                    $"{masterDataType} ERP preview failed.",
                    null,
                    fetch.Error),
                    cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                return Result<ErpMasterDataPreviewResultDto>.Failure(fetch.Error ?? "ERP fetch failed.");
            }

            // JSON parsing / validation of a large catalog is pure CPU work (no database access), so it runs off the
            // caller's (UI) thread. The database comparison below stays on true async EF calls.
            var fetched = fetch.Value;
            var parseResult = await Task.Run(
                () => fetched.NormalizedRecords is null
                    ? ParseRecords(fetched.RawJson, fetched.ResponseMappingJson, masterDataType)
                    : ValidateNormalizedRecords(fetched.NormalizedRecords, masterDataType),
                cancellationToken);
            var decisions = await BuildPreviewItemsAsync(masterDataType, parseResult, cancellationToken);

            foreach (var item in decisions)
            {
                run.AddItem(ErpMasterDataSyncItem.Create(
                    item.ProposedAction,
                    item.SourceIndex,
                    item.ExternalId,
                    item.Code,
                    item.Name,
                    LimitHistoryValue(item.MaterialType, MaterialTypeMaxLength),
                    item.IsActive,
                    item.ExistingLocalId,
                    item.ExistingSource,
                    item.ExistingName,
                    item.Reason,
                    _dateTimeProvider.UtcNow));
            }

            var counts = Count(decisions);
            run.MarkPreviewed(
                parseResult.ReceivedCount,
                parseResult.ValidCount,
                counts.Insert,
                counts.Update,
                counts.Deactivate,
                counts.Reactivate,
                counts.Skip,
                counts.Conflict,
                counts.Invalid,
                fetch.Value.DurationMilliseconds,
                _dateTimeProvider.UtcNow);

            await _auditTrailRepository.AddAsync(new AuditTrail(
                GetCurrentUserIdAsNullable(),
                $"{masterDataType}ErpPreviewCompleted",
                $"{masterDataType} ERP preview completed.",
                null,
                $"{BuildCountSummary(run)}; Protocol={fetch.Value.Protocol}"),
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<ErpMasterDataPreviewResultDto>.Success(MapPreview(run, decisions, fetch.Value.SafeRawResponsePreview, fetch.Value.StatusCode));
        }
        catch (OperationCanceledException)
        {
            run.Cancel(_dateTimeProvider.UtcNow);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (ErpMasterDataPreviewException ex)
        {
            // The message is user-presentable (for example the record ceiling was exceeded), so surface it as is.
            run.MarkFailed(ex.Message, stopwatch.ElapsedMilliseconds, _dateTimeProvider.UtcNow);
            await _auditTrailRepository.AddAsync(new AuditTrail(
                GetCurrentUserIdAsNullable(),
                $"{masterDataType}ErpPreviewFailed",
                $"{masterDataType} ERP preview failed.",
                null,
                ex.Message),
                CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
            return Result<ErpMasterDataPreviewResultDto>.Failure(ex.Message);
        }
        catch (Exception ex)
        {
            run.MarkFailed("ERP preview failed.", stopwatch.ElapsedMilliseconds, _dateTimeProvider.UtcNow);
            await _auditTrailRepository.AddAsync(new AuditTrail(
                GetCurrentUserIdAsNullable(),
                $"{masterDataType}ErpPreviewFailed",
                $"{masterDataType} ERP preview failed.",
                null,
                ex.Message),
                CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
            return Result<ErpMasterDataPreviewResultDto>.Failure("ERP preview failed. The error was logged.");
        }
    }

    public async Task<Result<ErpMasterDataSyncResultDto>> CommitAsync(
        ErpMasterDataSyncRequest request,
        CancellationToken cancellationToken = default)
    {
        var auth = EnsureAdminOrSuperAdmin();
        if (!auth.IsSuccess)
            return Result<ErpMasterDataSyncResultDto>.Failure(auth.Error!);

        var run = await _syncRunRepository.GetByIdWithItemsAsync(request.PreviewSyncRunId, cancellationToken);
        if (run is null)
            return Result<ErpMasterDataSyncResultDto>.Failure("Synchronization preview was not found.");

        if (run.Status != ErpMasterDataSyncStatus.Previewed)
            return Result<ErpMasterDataSyncResultDto>.Failure("Only previewed synchronization runs can be committed.");

        if (run.MasterDataType != request.MasterDataType)
            return Result<ErpMasterDataSyncResultDto>.Failure("Synchronization data type does not match the preview.");

        var resolutionMap = request.ConflictResolutions
            .Where(x => !string.IsNullOrWhiteSpace(x.NormalizedCode))
            .GroupBy(x => x.NormalizedCode.Trim().ToUpperInvariant())
            .ToDictionary(x => x.Key, x => x.Last().Resolution, StringComparer.Ordinal);

        if (run.Items.Any(x => x.Action == ErpMasterDataItemAction.Conflict &&
                               (!x.NormalizedCode.HasValue() ||
                                !resolutionMap.TryGetValue(x.NormalizedCode!, out var resolution) ||
                                resolution == ErpMasterDataConflictResolution.Unresolved)))
        {
            return Result<ErpMasterDataSyncResultDto>.Failure("Resolve all conflicts before importing.");
        }

        var importPlan = BuildImportPlan(run.Items, resolutionMap);
        if (importPlan.ImportableItems.Count == 0)
            return Result<ErpMasterDataSyncResultDto>.Failure("No importable ERP records remain in this preview.");

        var warnings = new List<string>();
        if (run.InvalidCount > 0)
            warnings.Add($"{run.InvalidCount:N0} invalid ERP records were skipped.");
        if (run.SkippedCount > 0)
            warnings.Add($"{run.SkippedCount:N0} ERP records required no master-data change.");
        if (importPlan.KeepLocalItems.Count > 0)
            warnings.Add($"{importPlan.KeepLocalItems.Count:N0} conflicts kept the existing local record.");

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                foreach (var item in importPlan.KeepLocalItems)
                {
                    item.ApplyFinalDecision(
                        ErpMasterDataItemAction.Skip,
                        ErpMasterDataConflictResolution.KeepLocalAndSkipErp,
                        "ERP record skipped by conflict resolution; local record kept.");
                }

                if (request.MasterDataType == ErpMasterDataType.Supplier)
                    await CommitSuppliersAsync(importPlan.ImportableItems, resolutionMap, token);
                else
                    await CommitMaterialsAsync(importPlan.ImportableItems, resolutionMap, token);

                var counts = Count(run.Items.Select(MapPreviewItem).ToList());
                run.MarkCommitted(
                    counts.Insert,
                    counts.Update,
                    counts.Deactivate,
                    counts.Reactivate,
                    counts.Skip,
                    counts.Conflict,
                    counts.Invalid,
                    _dateTimeProvider.UtcNow);

                await _auditTrailRepository.AddAsync(new AuditTrail(
                    GetCurrentUserIdAsNullable(),
                    $"{run.MasterDataType}ErpSyncCommitted",
                    $"{run.MasterDataType} ERP synchronization committed.",
                    null,
                    BuildCountSummary(run)),
                    token);
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            var category = ClassifyCommitFailure(ex);
            await LogCommitFailureAsync(ex, run, category);

            try
            {
                var failedRun = await _syncRunRepository.GetByIdAsync(request.PreviewSyncRunId, cancellationToken);
                if (failedRun is not null)
                {
                    failedRun.MarkFailed($"{category}: Synchronization commit failed.", null, _dateTimeProvider.UtcNow);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception statusException)
            {
                await LogCommitFailureAsync(statusException, run, "FailureStatusPersistence");
            }

            return Result<ErpMasterDataSyncResultDto>.Failure(GetSafeCommitFailureMessage(category));
        }

        var cacheWarning = await RefreshMasterDataCacheAfterCommitAsync(request.MasterDataType, run.Id);
        if (cacheWarning is not null)
            warnings.Add(cacheWarning);

        return Result<ErpMasterDataSyncResultDto>.Success(new ErpMasterDataSyncResultDto
        {
            SyncRunId = run.Id,
            MasterDataType = run.MasterDataType,
            Status = run.Status,
            InsertedCount = run.InsertedCount,
            UpdatedCount = run.UpdatedCount,
            DeactivatedCount = run.DeactivatedCount,
            ReactivatedCount = run.ReactivatedCount,
            SkippedCount = run.SkippedCount,
            ConflictCount = run.ConflictCount,
            InvalidCount = run.InvalidCount,
            CompletedAtUtc = run.CompletedAtUtc,
            Warnings = warnings,
            Failures = Array.Empty<string>()
        });
    }

    private async Task<string?> RefreshMasterDataCacheAfterCommitAsync(
        ErpMasterDataType masterDataType,
        long syncRunId)
    {
        if (_masterDataCache is null)
            return null;

        try
        {
            if (masterDataType == ErpMasterDataType.Supplier)
                await _masterDataCache.RefreshSuppliersAsync(CancellationToken.None);
            else
                await _masterDataCache.RefreshMaterialsAsync(CancellationToken.None);

            return null;
        }
        catch (Exception ex)
        {
            try
            {
                await _exceptionLogger.LogAsync(
                    ex,
                    "ERP master-data cache refresh failed after commit",
                    nameof(CommitAsync),
                    new ExceptionLogContext { MethodName = nameof(CommitAsync) }
                        .Add("SyncRunId", syncRunId)
                        .Add("MasterDataType", masterDataType),
                    CancellationToken.None);
            }
            catch
            {
                global::System.Diagnostics.Trace.TraceError(ex.ToString());
            }

            return $"{masterDataType} data was imported, but the lookup cache could not be refreshed. Use Refresh before the next weighing operation.";
        }
    }

    public async Task<Result<IReadOnlyList<ErpMasterDataSyncHistoryDto>>> GetHistoryAsync(
        ErpMasterDataType? type,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken cancellationToken = default)
    {
        var auth = EnsureAdminOrSuperAdmin();
        if (!auth.IsSuccess)
            return Result<IReadOnlyList<ErpMasterDataSyncHistoryDto>>.Failure(auth.Error!);

        var runs = await _syncRunRepository.SearchAsync(type, fromUtc, toUtc, cancellationToken);
        return Result<IReadOnlyList<ErpMasterDataSyncHistoryDto>>.Success(runs.Select(MapHistory).ToList());
    }

    public async Task<Result<ErpMasterDataPreviewResultDto>> GetRunDetailsAsync(
        long syncRunId,
        CancellationToken cancellationToken = default)
    {
        var auth = EnsureAdminOrSuperAdmin();
        if (!auth.IsSuccess)
            return Result<ErpMasterDataPreviewResultDto>.Failure(auth.Error!);

        var run = await _syncRunRepository.GetByIdWithItemsAsync(syncRunId, cancellationToken);
        if (run is null)
            return Result<ErpMasterDataPreviewResultDto>.Failure("Synchronization run was not found.");

        return Result<ErpMasterDataPreviewResultDto>.Success(MapPreview(run, run.Items.Select(MapPreviewItem).ToList(), null, null));
    }

    public async Task<Result> CancelPreviewAsync(long syncRunId, CancellationToken cancellationToken = default)
    {
        var auth = EnsureAdminOrSuperAdmin();
        if (!auth.IsSuccess)
            return Result.Failure(auth.Error!);

        var run = await _syncRunRepository.GetByIdAsync(syncRunId, cancellationToken);
        if (run is null)
            return Result.Failure("Synchronization run was not found.");

        run.Cancel(_dateTimeProvider.UtcNow);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task CommitSuppliersAsync(
        IReadOnlyList<ErpMasterDataSyncItem> importableItems,
        IReadOnlyDictionary<string, ErpMasterDataConflictResolution> resolutions,
        CancellationToken cancellationToken)
    {
        var codes = importableItems.Select(x => x.NormalizedCode).WhereNotEmpty().ToArray();
        var externalIds = importableItems.Select(x => x.ExternalId).WhereNotEmpty().ToArray();
        var byCode = (await _supplierRepository.GetByNormalizedCodesAsync(codes, cancellationToken))
            .ToDictionary(x => x.NormalizedCode, StringComparer.Ordinal);
        var byExternalId = (await _supplierRepository.GetErpManagedByExternalIdsAsync(externalIds, cancellationToken))
            .Where(x => x.ExternalId is not null)
            .ToDictionary(x => x.ExternalId!, StringComparer.OrdinalIgnoreCase);
        var byName = (await _supplierRepository.GetByNamesAsync(importableItems.Select(x => x.Name).WhereNotEmpty().ToArray(), cancellationToken))
            .ToDictionary(x => NormalizeName(x.Name), StringComparer.Ordinal);

        foreach (var item in importableItems.OrderBy(x => x.Id))
        {
            if (!item.NormalizedCode.HasValue() || !item.Code.HasValue() || !item.Name.HasValue())
                throw new InvalidOperationException("Import plan contains an invalid Supplier record.");

            var externalMatch = item.ExternalId.HasValue() && byExternalId.TryGetValue(item.ExternalId!, out var supplierByExternalId)
                ? supplierByExternalId
                : null;
            var codeMatch = byCode.TryGetValue(item.NormalizedCode!, out var supplierByCode) ? supplierByCode : null;
            if (externalMatch is not null && codeMatch is not null && externalMatch.Id != codeMatch.Id)
                throw PreviewChanged(ErpMasterDataType.Supplier, item);

            var existing = externalMatch ?? codeMatch;
            var finalAction = item.Action;
            var wasConflict = item.Action == ErpMasterDataItemAction.Conflict;
            if (item.Action == ErpMasterDataItemAction.Insert && existing is not null)
                throw PreviewChanged(ErpMasterDataType.Supplier, item);
            if (item.Action != ErpMasterDataItemAction.Insert &&
                !wasConflict &&
                (existing is null || item.ExistingLocalEntityId != existing.Id))
            {
                throw PreviewChanged(ErpMasterDataType.Supplier, item);
            }

            var nameKey = NormalizeName(item.Name!);
            if (byName.TryGetValue(nameKey, out var supplierByName) &&
                (existing is null || supplierByName.Id != existing.Id))
            {
                throw PreviewChanged(ErpMasterDataType.Supplier, item);
            }

            if (wasConflict)
            {
                var resolution = resolutions[item.NormalizedCode!];
                if (existing is null ||
                    existing.IsErpManaged ||
                    existing.Id != item.ExistingLocalEntityId)
                {
                    throw PreviewChanged(ErpMasterDataType.Supplier, item);
                }

                finalAction = ErpMasterDataItemAction.Update;
                item.ApplyFinalDecision(finalAction, resolution, "Existing local supplier converted to ERP-managed.");
            }

            if (existing is null)
            {
                if (finalAction != ErpMasterDataItemAction.Insert)
                    throw PreviewChanged(ErpMasterDataType.Supplier, item);

                var supplier = Supplier.CreateErp(item.Code!, item.Name!, item.ExternalId, item.RemoteIsActive.GetValueOrDefault(true), _dateTimeProvider.UtcNow);
                await _supplierRepository.AddAsync(supplier, cancellationToken);
                byCode[item.NormalizedCode!] = supplier;
                byName[nameKey] = supplier;
                if (item.ExternalId.HasValue())
                    byExternalId[item.ExternalId!] = supplier;
                item.ApplyFinalDecision(ErpMasterDataItemAction.Insert, item.ConflictResolution, item.Reason);
                continue;
            }

            if (!existing.IsErpManaged && !wasConflict)
                throw PreviewChanged(ErpMasterDataType.Supplier, item);

            RemoveCurrentKeys(byCode, byExternalId, byName, existing);
            existing.ApplyErpSync(
                item.Code!,
                item.Name!,
                item.ExternalId,
                item.RemoteIsActive.GetValueOrDefault(true),
                _dateTimeProvider.UtcNow,
                MasterDataConflictStatus.None);
            byCode[existing.NormalizedCode] = existing;
            byName[NormalizeName(existing.Name)] = existing;
            if (existing.ExternalId.HasValue())
                byExternalId[existing.ExternalId!] = existing;

            item.ApplyFinalDecision(finalAction, item.ConflictResolution, item.Reason);
        }
    }

    private async Task CommitMaterialsAsync(
        IReadOnlyList<ErpMasterDataSyncItem> importableItems,
        IReadOnlyDictionary<string, ErpMasterDataConflictResolution> resolutions,
        CancellationToken cancellationToken)
    {
        var codes = importableItems.Select(x => x.NormalizedCode).WhereNotEmpty().ToArray();
        var externalIds = importableItems.Select(x => x.ExternalId).WhereNotEmpty().ToArray();
        var byCode = (await _materialRepository.GetByNormalizedCodesAsync(codes, cancellationToken))
            .ToDictionary(x => x.NormalizedCode, StringComparer.Ordinal);
        var byExternalId = (await _materialRepository.GetErpManagedByExternalIdsAsync(externalIds, cancellationToken))
            .Where(x => x.ExternalId is not null)
            .ToDictionary(x => x.ExternalId!, StringComparer.OrdinalIgnoreCase);
        var byName = (await _materialRepository.GetByNamesAsync(importableItems.Select(x => x.Name).WhereNotEmpty().ToArray(), cancellationToken))
            .ToDictionary(x => NormalizeName(x.Name), StringComparer.Ordinal);

        foreach (var item in importableItems.OrderBy(x => x.Id))
        {
            if (!item.NormalizedCode.HasValue() || !item.Code.HasValue() || !item.Name.HasValue())
                throw new InvalidOperationException("Import plan contains an invalid Material record.");

            var externalMatch = item.ExternalId.HasValue() && byExternalId.TryGetValue(item.ExternalId!, out var materialByExternalId)
                ? materialByExternalId
                : null;
            var codeMatch = byCode.TryGetValue(item.NormalizedCode!, out var materialByCode) ? materialByCode : null;
            if (externalMatch is not null && codeMatch is not null && externalMatch.Id != codeMatch.Id)
                throw PreviewChanged(ErpMasterDataType.Material, item);

            var existing = externalMatch ?? codeMatch;
            var localMaterialType = existing?.MaterialType ?? Material.LocalDefaultMaterialType;
            var finalAction = item.Action;
            var wasConflict = item.Action == ErpMasterDataItemAction.Conflict;
            if (item.Action == ErpMasterDataItemAction.Insert && existing is not null)
                throw PreviewChanged(ErpMasterDataType.Material, item);
            if (item.Action != ErpMasterDataItemAction.Insert &&
                !wasConflict &&
                (existing is null || item.ExistingLocalEntityId != existing.Id))
            {
                throw PreviewChanged(ErpMasterDataType.Material, item);
            }

            var nameKey = NormalizeName(item.Name!);
            if (byName.TryGetValue(nameKey, out var materialByName) &&
                (existing is null || materialByName.Id != existing.Id))
            {
                throw PreviewChanged(ErpMasterDataType.Material, item);
            }

            if (wasConflict)
            {
                var resolution = resolutions[item.NormalizedCode!];
                if (existing is null ||
                    existing.IsErpManaged ||
                    existing.Id != item.ExistingLocalEntityId)
                {
                    throw PreviewChanged(ErpMasterDataType.Material, item);
                }

                finalAction = ErpMasterDataItemAction.Update;
                item.ApplyFinalDecision(finalAction, resolution, "Existing local material converted to ERP-managed.");
            }

            if (existing is null)
            {
                if (finalAction != ErpMasterDataItemAction.Insert)
                    throw PreviewChanged(ErpMasterDataType.Material, item);

                var material = Material.CreateErp(
                    item.Code!,
                    item.Name!,
                    localMaterialType,
                    item.ExternalId,
                    item.RemoteIsActive.GetValueOrDefault(true),
                    _dateTimeProvider.UtcNow);
                await _materialRepository.AddAsync(material, cancellationToken);
                byCode[item.NormalizedCode!] = material;
                byName[nameKey] = material;
                if (item.ExternalId.HasValue())
                    byExternalId[item.ExternalId!] = material;
                item.ApplyFinalDecision(ErpMasterDataItemAction.Insert, item.ConflictResolution, item.Reason);
                continue;
            }

            if (!existing.IsErpManaged && !wasConflict)
                throw PreviewChanged(ErpMasterDataType.Material, item);

            RemoveCurrentKeys(byCode, byExternalId, byName, existing);
            existing.ApplyErpSync(
                item.Code!,
                item.Name!,
                localMaterialType,
                item.ExternalId,
                item.RemoteIsActive.GetValueOrDefault(true),
                _dateTimeProvider.UtcNow,
                MasterDataConflictStatus.None);
            byCode[existing.NormalizedCode] = existing;
            byName[NormalizeName(existing.Name)] = existing;
            if (existing.ExternalId.HasValue())
                byExternalId[existing.ExternalId!] = existing;

            item.ApplyFinalDecision(finalAction, item.ConflictResolution, item.Reason);
        }
    }

    private async Task<IReadOnlyList<ErpMasterDataPreviewItemDto>> BuildPreviewItemsAsync(
        ErpMasterDataType type,
        ParsedRecords parsed,
        CancellationToken cancellationToken)
    {
        var allNormalizedCodes = parsed.ValidRecords.Select(x => NormalizeCode(x.Code)).ToArray();
        var normalizedCodes = allNormalizedCodes.Distinct(StringComparer.Ordinal).ToArray();
        var externalIds = parsed.ValidRecords.Select(x => x.ExternalId).WhereNotEmpty().ToArray();
        var names = parsed.ValidRecords.Select(x => x.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var duplicateCodes = allNormalizedCodes
            .GroupBy(x => x, StringComparer.Ordinal)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToHashSet(StringComparer.Ordinal);
        var duplicateNames = parsed.ValidRecords
            .GroupBy(x => NormalizeName(x.Name), StringComparer.Ordinal)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToHashSet(StringComparer.Ordinal);
        var duplicateExternalIds = parsed.ValidRecords
            .Where(x => x.ExternalId.HasValue())
            .GroupBy(x => x.ExternalId!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (type == ErpMasterDataType.Supplier)
        {
            var byCode = (await _supplierRepository.GetByNormalizedCodesAsync(normalizedCodes, cancellationToken))
                .ToDictionary(x => x.NormalizedCode, StringComparer.Ordinal);
            var byExternalId = (await _supplierRepository.GetErpManagedByExternalIdsAsync(externalIds, cancellationToken))
                .Where(x => x.ExternalId is not null)
                .ToDictionary(x => x.ExternalId!, StringComparer.OrdinalIgnoreCase);
            var byName = (await _supplierRepository.GetByNamesAsync(names, cancellationToken))
                .ToDictionary(x => NormalizeName(x.Name), StringComparer.Ordinal);

            return BuildSupplierPreview(parsed, duplicateCodes, duplicateNames, duplicateExternalIds, byCode, byExternalId, byName);
        }
        else
        {
            var byCode = (await _materialRepository.GetByNormalizedCodesAsync(normalizedCodes, cancellationToken))
                .ToDictionary(x => x.NormalizedCode, StringComparer.Ordinal);
            var byExternalId = (await _materialRepository.GetErpManagedByExternalIdsAsync(externalIds, cancellationToken))
                .Where(x => x.ExternalId is not null)
                .ToDictionary(x => x.ExternalId!, StringComparer.OrdinalIgnoreCase);
            var byName = (await _materialRepository.GetByNamesAsync(names, cancellationToken))
                .ToDictionary(x => NormalizeName(x.Name), StringComparer.Ordinal);

            return BuildMaterialPreview(parsed, duplicateCodes, duplicateNames, duplicateExternalIds, byCode, byExternalId, byName);
        }
    }

    private static IReadOnlyList<ErpMasterDataPreviewItemDto> BuildSupplierPreview(
        ParsedRecords parsed,
        HashSet<string> duplicateCodes,
        HashSet<string> duplicateNames,
        HashSet<string> duplicateExternalIds,
        Dictionary<string, Supplier> byCode,
        Dictionary<string, Supplier> byExternalId,
        Dictionary<string, Supplier> byName)
    {
        var items = new List<ErpMasterDataPreviewItemDto>(parsed.InvalidItems);
        foreach (var record in parsed.ValidRecords)
        {
            var normalized = NormalizeCode(record.Code);
            if (duplicateCodes.Contains(normalized))
            {
                items.Add(Invalid(record, "Supplier Code appears more than once in the ERP response."));
                continue;
            }

            if (duplicateNames.Contains(NormalizeName(record.Name)))
            {
                items.Add(Invalid(record, "Supplier Name appears more than once in the ERP response and cannot satisfy the local unique-name rule."));
                continue;
            }

            if (record.ExternalId.HasValue() && duplicateExternalIds.Contains(record.ExternalId!))
            {
                items.Add(Invalid(record, "Supplier External ID appears more than once in the ERP response."));
                continue;
            }

            var externalMatch = record.ExternalId.HasValue() && byExternalId.TryGetValue(record.ExternalId!, out var supplierByExternalId)
                ? supplierByExternalId
                : null;
            var codeMatch = byCode.TryGetValue(normalized, out var supplierByCode) ? supplierByCode : null;
            if (externalMatch is not null && codeMatch is not null && externalMatch.Id != codeMatch.Id)
            {
                items.Add(ToPreview(record, ErpMasterDataItemAction.Conflict, codeMatch.Id, codeMatch.Source, codeMatch.Name, "ERP external ID matches one supplier, but the ERP code is already used by another local supplier."));
                continue;
            }

            var existing = externalMatch ?? codeMatch;
            var nameMatch = byName.TryGetValue(NormalizeName(record.Name), out var supplierByName) ? supplierByName : null;
            if (nameMatch is not null && (existing is null || nameMatch.Id != existing.Id))
            {
                items.Add(Invalid(record, "Supplier Name is already used by another local Supplier."));
                continue;
            }

            if (existing is null && !record.IsActive)
            {
                items.Add(ToPreview(record, ErpMasterDataItemAction.Skip, null, null, null, BuildReason(record, existing)));
                continue;
            }

            items.Add(ToPreview(record, Decide(record, existing), existing?.Id, existing?.Source, existing?.Name, BuildReason(record, existing)));
        }

        return items.OrderBy(x => x.SourceIndex).ToList();
    }

    private static IReadOnlyList<ErpMasterDataPreviewItemDto> BuildMaterialPreview(
        ParsedRecords parsed,
        HashSet<string> duplicateCodes,
        HashSet<string> duplicateNames,
        HashSet<string> duplicateExternalIds,
        Dictionary<string, Material> byCode,
        Dictionary<string, Material> byExternalId,
        Dictionary<string, Material> byName)
    {
        var items = new List<ErpMasterDataPreviewItemDto>(parsed.InvalidItems);
        foreach (var record in parsed.ValidRecords)
        {
            var normalized = NormalizeCode(record.Code);
            if (duplicateCodes.Contains(normalized))
            {
                items.Add(Invalid(record, "Material Code appears more than once in the ERP response."));
                continue;
            }

            if (duplicateNames.Contains(NormalizeName(record.Name)))
            {
                items.Add(Invalid(record, "Material Name appears more than once in the ERP response and cannot satisfy the local unique-name rule."));
                continue;
            }

            if (record.ExternalId.HasValue() && duplicateExternalIds.Contains(record.ExternalId!))
            {
                items.Add(Invalid(record, "Material External ID appears more than once in the ERP response."));
                continue;
            }

            var externalMatch = record.ExternalId.HasValue() && byExternalId.TryGetValue(record.ExternalId!, out var materialByExternalId)
                ? materialByExternalId
                : null;
            var codeMatch = byCode.TryGetValue(normalized, out var materialByCode) ? materialByCode : null;
            if (externalMatch is not null && codeMatch is not null && externalMatch.Id != codeMatch.Id)
            {
                items.Add(ToPreview(record, ErpMasterDataItemAction.Conflict, codeMatch.Id, codeMatch.Source, codeMatch.Name, "ERP external ID matches one material, but the ERP code is already used by another local material."));
                continue;
            }

            var existing = externalMatch ?? codeMatch;
            var nameMatch = byName.TryGetValue(NormalizeName(record.Name), out var materialByName) ? materialByName : null;
            if (nameMatch is not null && (existing is null || nameMatch.Id != existing.Id))
            {
                items.Add(Invalid(record, "Material Name is already used by another local Material."));
                continue;
            }

            if (existing is null && !record.IsActive)
            {
                items.Add(ToPreview(record, ErpMasterDataItemAction.Skip, null, null, null, BuildReason(record, existing)));
                continue;
            }

            items.Add(ToPreview(record, Decide(record, existing), existing?.Id, existing?.Source, existing?.Name, BuildReason(record, existing)));
        }

        return items.OrderBy(x => x.SourceIndex).ToList();
    }

    private ParsedRecords ParseRecords(string rawJson, string mappingJson, ErpMasterDataType type)
    {
        var parse = _previewParser.ParseRows(rawJson, mappingJson, MaxRecords);
        if (!parse.IsSuccess || parse.Value is null)
            throw new ErpMasterDataPreviewException(parse.Error ?? "ERP response could not be parsed.");

        var valid = new List<ErpMasterDataRecordDto>();
        var invalid = new List<ErpMasterDataPreviewItemDto>();
        var index = 0;

        foreach (var row in parse.Value)
        {
            index++;
            var code = Get(row, "code");
            var name = Get(row, "name");
            var externalId = Get(row, "external_id");
            var materialType = Get(row, "material_type");
            var active = ParseBool(Get(row, "is_active"));
            var candidate = new ErpMasterDataRecordDto
            {
                SourceIndex = index,
                ExternalId = externalId?.Trim(),
                Code = code?.Trim() ?? string.Empty,
                Name = name?.Trim() ?? string.Empty,
                MaterialType = materialType?.Trim(),
                IsActive = active ?? true,
                ValidationError = Get(row, "__mapping_error")
            };
            var validationError = ValidateRecord(candidate, type);
            if (validationError is not null)
            {
                invalid.Add(Invalid(candidate, validationError));
                continue;
            }

            valid.Add(candidate);
        }

        return new ParsedRecords(parse.Value.Count, valid.Count, valid, invalid);
    }

    private static ParsedRecords ValidateNormalizedRecords(
        IReadOnlyList<ErpMasterDataRecordDto> records,
        ErpMasterDataType type)
    {
        if (records.Count > MaxRecords)
            throw new ErpMasterDataPreviewException(
                $"ERP returned {records.Count} {type} records, which exceeds the maximum allowed record count of {MaxRecords}. " +
                "Nothing was loaded. Narrow the ERP filter for this data type and try again.");

        var valid = new List<ErpMasterDataRecordDto>();
        var invalid = new List<ErpMasterDataPreviewItemDto>();
        foreach (var record in records)
        {
            var candidate = new ErpMasterDataRecordDto
            {
                SourceIndex = record.SourceIndex,
                ExternalId = record.ExternalId?.Trim(),
                Code = record.Code?.Trim() ?? string.Empty,
                Name = record.Name?.Trim() ?? string.Empty,
                MaterialType = record.MaterialType?.Trim(),
                IsActive = record.IsActive,
                ValidationError = record.ValidationError
            };
            var validationError = ValidateRecord(candidate, type);
            if (validationError is not null)
            {
                invalid.Add(Invalid(candidate, validationError));
                continue;
            }

            valid.Add(candidate);
        }

        return new ParsedRecords(records.Count, valid.Count, valid, invalid);
    }

    private static string? ValidateRecord(ErpMasterDataRecordDto record, ErpMasterDataType type)
    {
        var label = type.ToString();
        if (record.ValidationError.HasValue())
            return record.ValidationError!.Trim();

        if (!record.Code.HasValue())
            return $"{label} Code is missing.";
        if (record.Code.Length > CodeMaxLength)
            return $"{label} Code exceeds the maximum length of {CodeMaxLength} characters.";
        if (NormalizeCode(record.Code).Length > CodeMaxLength)
            return $"{label} normalized Code exceeds the maximum length of {CodeMaxLength} characters.";

        if (!record.Name.HasValue())
            return $"{label} Name is missing.";
        if (record.Name.Length > NameMaxLength)
            return $"{label} Name exceeds the maximum length of {NameMaxLength} characters.";

        if (record.ExternalId.HasValue() && record.ExternalId!.Length > ExternalIdMaxLength)
            return $"{label} External ID exceeds the maximum length of {ExternalIdMaxLength} characters.";

        return null;
    }

    private static ErpMasterDataItemAction Decide<T>(ErpMasterDataRecordDto record, T? existing)
        where T : class
    {
        if (existing is null)
            return record.IsActive ? ErpMasterDataItemAction.Insert : ErpMasterDataItemAction.Skip;

        var source = existing switch
        {
            Supplier supplier => supplier.Source,
            Material material => material.Source,
            _ => MasterDataSource.Local
        };

        if (source == MasterDataSource.Local)
            return ErpMasterDataItemAction.Conflict;

        var isActive = existing switch
        {
            Supplier supplier => supplier.IsActive,
            Material material => material.IsActive,
            _ => true
        };

        if (isActive && !record.IsActive)
            return ErpMasterDataItemAction.Deactivate;

        if (!isActive && record.IsActive)
            return ErpMasterDataItemAction.Reactivate;

        var name = existing switch
        {
            Supplier supplier => supplier.Name,
            Material material => material.Name,
            _ => string.Empty
        };

        var externalId = existing switch
        {
            Supplier supplier => supplier.ExternalId,
            Material material => material.ExternalId,
            _ => null
        };

        var code = existing switch
        {
            Supplier supplier => supplier.Code,
            Material material => material.Code,
            _ => string.Empty
        };

        if (!string.Equals(name, record.Name, StringComparison.Ordinal) ||
            !string.Equals(code, record.Code, StringComparison.Ordinal) ||
            !string.Equals(externalId, record.ExternalId, StringComparison.OrdinalIgnoreCase))
        {
            return ErpMasterDataItemAction.Update;
        }

        return ErpMasterDataItemAction.Skip;
    }

    private static string BuildReason<T>(ErpMasterDataRecordDto record, T? existing)
        where T : class
    {
        if (existing is null)
            return record.IsActive
                ? "New ERP record will be inserted."
                : "New inactive ERP record will not be created locally.";

        var source = existing switch
        {
            Supplier supplier => supplier.Source,
            Material material => material.Source,
            _ => MasterDataSource.Local
        };

        if (source == MasterDataSource.Local)
            return "A local record already uses this code. Select how the conflict should be resolved before importing.";

        if (!record.IsActive)
            return "ERP record is inactive; matching ERP-managed local record will be inactive.";

        return "ERP-managed local record will be refreshed or skipped if unchanged.";
    }

    private static T? ResolveExisting<T>(
        Dictionary<string, T> byCode,
        Dictionary<string, T> byExternalId,
        ErpMasterDataSyncItem item)
        where T : class
    {
        return ResolveExisting(byCode, byExternalId, item.NormalizedCode, item.ExternalId);
    }

    private static T? ResolveExisting<T>(
        Dictionary<string, T> byCode,
        Dictionary<string, T> byExternalId,
        string? normalizedCode,
        string? externalId)
        where T : class
    {
        if (externalId.HasValue() && byExternalId.TryGetValue(externalId!, out var externalMatch))
            return externalMatch;

        if (normalizedCode.HasValue() && byCode.TryGetValue(normalizedCode!, out var codeMatch))
            return codeMatch;

        return null;
    }

    private static ErpMasterDataPreviewItemDto ToPreview<T>(
        ErpMasterDataRecordDto record,
        ErpMasterDataItemAction action,
        int? existingId,
        MasterDataSource? existingSource,
        string? existingName,
        string reason)
        where T : class
    {
        return ToPreview(record, action, existingId, existingSource, existingName, reason);
    }

    private static ErpMasterDataPreviewItemDto ToPreview(
        ErpMasterDataRecordDto record,
        ErpMasterDataItemAction action,
        int? existingId,
        MasterDataSource? existingSource,
        string? existingName,
        string reason)
    {
        return new ErpMasterDataPreviewItemDto
        {
            SourceIndex = record.SourceIndex,
            ExternalId = record.ExternalId,
            Code = record.Code,
            Name = record.Name,
            MaterialType = record.MaterialType,
            IsActive = record.IsActive,
            ProposedAction = action,
            ExistingLocalId = existingId,
            ExistingSource = existingSource,
            ExistingName = existingName,
            Reason = reason,
            CanImport = IsDirectImportAction(action),
            HasConflict = action == ErpMasterDataItemAction.Conflict
        };
    }

    private static ErpMasterDataPreviewItemDto Invalid(
        int sourceIndex,
        string? externalId,
        string? code,
        string? name,
        string? materialType,
        bool? isActive,
        string reason)
    {
        return new ErpMasterDataPreviewItemDto
        {
            SourceIndex = sourceIndex,
            ExternalId = externalId,
            Code = code,
            Name = name,
            MaterialType = materialType,
            IsActive = isActive,
            ProposedAction = ErpMasterDataItemAction.Invalid,
            Reason = reason,
            CanImport = false
        };
    }

    private static ErpMasterDataPreviewItemDto Invalid(ErpMasterDataRecordDto record, string reason)
    {
        return Invalid(
            record.SourceIndex,
            LimitHistoryValue(record.ExternalId, ExternalIdMaxLength),
            LimitHistoryValue(record.Code, CodeMaxLength),
            LimitHistoryValue(record.Name, NameMaxLength),
            LimitHistoryValue(record.MaterialType, MaterialTypeMaxLength),
            record.IsActive,
            reason);
    }

    private static string? LimitHistoryValue(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static ErpMasterDataPreviewItemDto MapPreviewItem(ErpMasterDataSyncItem item)
    {
        return new ErpMasterDataPreviewItemDto
        {
            SourceIndex = item.SourceIndex,
            ExternalId = item.ExternalId,
            Code = item.Code,
            Name = item.Name,
            MaterialType = item.MaterialType,
            IsActive = item.RemoteIsActive,
            ProposedAction = item.Action,
            ExistingLocalId = item.ExistingLocalEntityId,
            ExistingSource = item.ExistingSource,
            ExistingName = item.ExistingNameSnapshot,
            Reason = item.Reason,
            CanImport = IsDirectImportAction(item.Action),
            HasConflict = item.Action == ErpMasterDataItemAction.Conflict
        };
    }

    private static ErpMasterDataPreviewResultDto MapPreview(
        ErpMasterDataSyncRun run,
        IReadOnlyList<ErpMasterDataPreviewItemDto> items,
        string? rawPreview,
        int? httpStatusCode)
    {
        return new ErpMasterDataPreviewResultDto
        {
            MasterDataType = run.MasterDataType,
            SyncRunId = run.Id,
            ReceivedCount = run.ReceivedCount,
            ValidCount = run.ValidCount,
            InsertCount = run.InsertedCount,
            UpdateCount = run.UpdatedCount,
            DeactivateCount = run.DeactivatedCount,
            ReactivateCount = run.ReactivatedCount,
            SkipCount = run.SkippedCount,
            ConflictCount = run.ConflictCount,
            InvalidCount = run.InvalidCount,
            Items = items,
            SafeRawResponsePreview = rawPreview,
            CanCommit = run.Status == ErpMasterDataSyncStatus.Previewed &&
                        items.Any(x => IsDirectImportAction(x.ProposedAction)) &&
                        items.All(x => !x.HasConflict),
            EndpointSnapshot = run.EndpointSnapshot,
            HttpStatusCode = httpStatusCode,
            DurationMilliseconds = run.DurationMilliseconds
        };
    }

    private static ErpMasterDataSyncHistoryDto MapHistory(ErpMasterDataSyncRun run)
    {
        return new ErpMasterDataSyncHistoryDto
        {
            SyncRunId = run.Id,
            MasterDataType = run.MasterDataType,
            Status = run.Status,
            StartedAtUtc = run.StartedAtUtc,
            CompletedAtUtc = run.CompletedAtUtc,
            StartedBy = run.StartedByUsernameSnapshot,
            ReceivedCount = run.ReceivedCount,
            InsertedCount = run.InsertedCount,
            UpdatedCount = run.UpdatedCount,
            DeactivatedCount = run.DeactivatedCount,
            ReactivatedCount = run.ReactivatedCount,
            ConflictCount = run.ConflictCount,
            InvalidCount = run.InvalidCount,
            SkippedCount = run.SkippedCount,
            DurationMilliseconds = run.DurationMilliseconds,
            ErrorSummary = run.ErrorSummary
        };
    }

    private static Counts Count(IReadOnlyList<ErpMasterDataPreviewItemDto> items)
    {
        return new Counts(
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Insert),
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Update),
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Deactivate),
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Reactivate),
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Skip),
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Conflict),
            items.Count(x => x.ProposedAction == ErpMasterDataItemAction.Invalid));
    }

    private static bool IsDirectImportAction(ErpMasterDataItemAction action)
    {
        return action is ErpMasterDataItemAction.Insert or
            ErpMasterDataItemAction.Update or
            ErpMasterDataItemAction.Reactivate or
            ErpMasterDataItemAction.Deactivate;
    }

    private static ImportPlan BuildImportPlan(
        IReadOnlyCollection<ErpMasterDataSyncItem> items,
        IReadOnlyDictionary<string, ErpMasterDataConflictResolution> resolutions)
    {
        var importable = new List<ErpMasterDataSyncItem>();
        var keepLocal = new List<ErpMasterDataSyncItem>();

        foreach (var item in items)
        {
            if (item.Action is ErpMasterDataItemAction.Insert or
                ErpMasterDataItemAction.Update or
                ErpMasterDataItemAction.Reactivate or
                ErpMasterDataItemAction.Deactivate)
            {
                importable.Add(item);
                continue;
            }

            if (item.Action != ErpMasterDataItemAction.Conflict || !item.NormalizedCode.HasValue())
                continue;

            var resolution = resolutions[item.NormalizedCode!];
            if (resolution == ErpMasterDataConflictResolution.ConvertLocalToErpManaged)
                importable.Add(item);
            else if (resolution == ErpMasterDataConflictResolution.KeepLocalAndSkipErp)
                keepLocal.Add(item);
        }

        return new ImportPlan(importable, keepLocal);
    }

    private static MasterDataChangedAfterPreviewException PreviewChanged(
        ErpMasterDataType type,
        ErpMasterDataSyncItem item)
    {
        return new MasterDataChangedAfterPreviewException(
            type,
            item.Code,
            item.Action,
            "Master data changed after the preview.");
    }

    private static void RemoveCurrentKeys<T>(
        Dictionary<string, T> byCode,
        Dictionary<string, T> byExternalId,
        Dictionary<string, T> byName,
        T entity)
        where T : class
    {
        var code = entity switch
        {
            Supplier supplier => supplier.NormalizedCode,
            Material material => material.NormalizedCode,
            _ => null
        };
        var externalId = entity switch
        {
            Supplier supplier => supplier.ExternalId,
            Material material => material.ExternalId,
            _ => null
        };
        var name = entity switch
        {
            Supplier supplier => supplier.Name,
            Material material => material.Name,
            _ => null
        };

        RemoveIfSame(byCode, code, entity);
        RemoveIfSame(byExternalId, externalId, entity);
        RemoveIfSame(byName, name.HasValue() ? NormalizeName(name!) : null, entity);
    }

    private static void RemoveIfSame<T>(Dictionary<string, T> lookup, string? key, T entity)
        where T : class
    {
        if (key.HasValue() && lookup.TryGetValue(key!, out var current) && ReferenceEquals(current, entity))
            lookup.Remove(key!);
    }

    private async Task LogCommitFailureAsync(
        Exception exception,
        ErpMasterDataSyncRun run,
        string category)
    {
        var itemException = FindException<MasterDataChangedAfterPreviewException>(exception);
        var context = new ExceptionLogContext { MethodName = nameof(CommitAsync) }
            .Add("SyncRunId", run.Id)
            .Add("MasterDataType", run.MasterDataType)
            .Add("Operation", itemException is null ? "AtomicTransaction" : "CommitItemRevalidation")
            .Add("FailureCategory", category)
            .Add("Code", itemException?.Code)
            .Add("EntityAction", itemException?.Action)
            .Add("SqlErrorNumber", TryGetSqlErrorNumber(exception));

        await _exceptionLogger.LogAsync(
            exception,
            "ERP master-data synchronization commit failed",
            nameof(ErpMasterDataSyncService),
            context,
            CancellationToken.None);
    }

    private static string ClassifyCommitFailure(Exception exception)
    {
        if (FindException<MasterDataChangedAfterPreviewException>(exception) is not null ||
            ContainsExceptionType(exception, "DbUpdateConcurrencyException"))
        {
            return "Concurrency";
        }

        var sqlNumber = TryGetSqlErrorNumber(exception);
        if (sqlNumber is 2601 or 2627)
        {
            return exception.ToString().Contains("NormalizedCode", StringComparison.OrdinalIgnoreCase)
                ? "DuplicateCode"
                : "DatabaseConstraint";
        }

        if (sqlNumber is 8152 or 2628 or 547 or 515)
            return "DatabaseConstraint";
        if (sqlNumber is -2 or 2 or 53 or 64 or 233 or 258)
            return "DatabaseUnavailable";
        if (exception is ArgumentException || ContainsExceptionType(exception, "ValidationException"))
            return "Validation";

        return "Unknown";
    }

    private static string GetSafeCommitFailureMessage(string category)
    {
        return category switch
        {
            "Concurrency" => "Master data changed after the preview. Refresh the ERP preview and try again.",
            "DuplicateCode" => "A Supplier or Material code was added after the preview. Refresh the ERP preview and try again.",
            "Validation" => "ERP master data failed validation during commit. Refresh the ERP preview and review invalid records.",
            "DatabaseUnavailable" => "TruckMate could not complete the synchronization because the database is unavailable. Try again or contact system support.",
            "DatabaseConstraint" => "The database rejected one or more master-data changes. No master data was imported; refresh the preview and review the ERP data.",
            _ => "Synchronization commit failed. No master data was imported. Technical details were logged for support."
        };
    }

    private static int? TryGetSqlErrorNumber(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (!string.Equals(current.GetType().Name, "SqlException", StringComparison.Ordinal))
                continue;

            var value = current.GetType().GetProperty("Number")?.GetValue(current);
            return value is int number ? number : null;
        }

        return null;
    }

    private static bool ContainsExceptionType(Exception exception, string typeName)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (string.Equals(current.GetType().Name, typeName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static TException? FindException<TException>(Exception exception)
        where TException : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (current is TException typed)
                return typed;
        }

        return null;
    }

    private static Result ValidateEndpoint(ErpIntegrationProfile profile, ErpMasterDataType type)
    {
        var protocol = type == ErpMasterDataType.Supplier
            ? profile.SupplierInboundProtocol
            : profile.MaterialInboundProtocol;

        if (protocol == ErpInboundProtocol.OdooWebJsonRpc)
        {
            return type switch
            {
                ErpMasterDataType.Supplier when !profile.SupplierGetEnabled => Result.Failure("Supplier inbound synchronization is disabled."),
                ErpMasterDataType.Material when !profile.MaterialGetEnabled => Result.Failure("Material inbound synchronization is disabled."),
                _ => Result.Success()
            };
        }

        return type switch
        {
            ErpMasterDataType.Supplier when !profile.SupplierGetEnabled => Result.Failure("Supplier GET endpoint is disabled."),
            ErpMasterDataType.Supplier when string.IsNullOrWhiteSpace(profile.SupplierGetEndpoint) => Result.Failure("Supplier GET endpoint is not configured."),
            ErpMasterDataType.Material when !profile.MaterialGetEnabled => Result.Failure("Material GET endpoint is disabled."),
            ErpMasterDataType.Material when string.IsNullOrWhiteSpace(profile.MaterialGetEndpoint) => Result.Failure("Material GET endpoint is not configured."),
            _ => Result.Success()
        };
    }

    private static string? GetEndpointSnapshot(ErpIntegrationProfile profile, ErpMasterDataType type)
    {
        var protocol = type == ErpMasterDataType.Supplier
            ? profile.SupplierInboundProtocol
            : profile.MaterialInboundProtocol;

        return protocol == ErpInboundProtocol.OdooWebJsonRpc
            ? $"{profile.OdooBaseUrl?.TrimEnd('/')}/web/dataset/call_kw/{(type == ErpMasterDataType.Supplier ? profile.SupplierModel : profile.MaterialModel)}/search_read"
            : type == ErpMasterDataType.Supplier
                ? profile.SupplierGetEndpoint
                : profile.MaterialGetEndpoint;
    }

    private static string? GetMappingSnapshot(ErpIntegrationProfile profile, ErpMasterDataType type)
    {
        var protocol = type == ErpMasterDataType.Supplier
            ? profile.SupplierInboundProtocol
            : profile.MaterialInboundProtocol;

        if (protocol == ErpInboundProtocol.OdooWebJsonRpc)
        {
            return type == ErpMasterDataType.Supplier
                ? $"Protocol=OdooWebJsonRpc; Model={profile.SupplierModel}; ExternalId={profile.SupplierExternalIdField}; Code={profile.SupplierCodeField}; Name={profile.SupplierNameField}; Active={profile.SupplierActiveField}"
                : $"Protocol=OdooWebJsonRpc; Model={profile.MaterialModel}; ExternalId={profile.MaterialExternalIdField}; Code={profile.MaterialCodeField}; Name={profile.MaterialNameField}; Active={profile.MaterialActiveField}";
        }

        return type == ErpMasterDataType.Supplier
            ? profile.SupplierResponseMappingJson
            : profile.MaterialResponseMappingJson;
    }

    private Result EnsureAdminOrSuperAdmin()
    {
        var currentUser = _userContext.GetCurrentUser();
        return ErpAuthorizationPolicy.CanSynchronizeMasterData(currentUser)
            ? Result.Success()
            : Result.Failure("Only Operator, Admin and Super Admin can synchronize ERP master data.");
    }

    private long GetCurrentUserId()
    {
        var currentUser = _userContext.GetCurrentUser();
        return currentUser.UserId > 0 ? currentUser.UserId : 1;
    }

    private int? GetCurrentUserIdAsNullable()
    {
        var currentUser = _userContext.GetCurrentUser();
        return currentUser.UserId > 0 ? currentUser.UserId : null;
    }

    private string GetCurrentUsername()
    {
        var currentUser = _userContext.GetCurrentUser();
        return currentUser.Username.HasValue() ? currentUser.Username : "Unknown";
    }

    private static string BuildCountSummary(ErpMasterDataSyncRun run)
    {
        return $"Run={run.Id}; Type={run.MasterDataType}; Received={run.ReceivedCount}; Inserted={run.InsertedCount}; Updated={run.UpdatedCount}; Deactivated={run.DeactivatedCount}; Reactivated={run.ReactivatedCount}; Conflicts={run.ConflictCount}; Invalid={run.InvalidCount}; Skipped={run.SkippedCount}";
    }

    private static string? Get(IReadOnlyDictionary<string, string?> row, string key)
    {
        return row.TryGetValue(key, out var value) ? value : null;
    }

    private static bool? ParseBool(string? value)
    {
        if (!value.HasValue())
            return null;

        if (bool.TryParse(value, out var parsed))
            return parsed;

        return value!.Trim() switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
    }

    private static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();
    private static string NormalizeName(string name) => name.Trim().ToUpperInvariant();

    private sealed record ParsedRecords(
        int ReceivedCount,
        int ValidCount,
        IReadOnlyList<ErpMasterDataRecordDto> ValidRecords,
        IReadOnlyList<ErpMasterDataPreviewItemDto> InvalidItems);

    private sealed record Counts(
        int Insert,
        int Update,
        int Deactivate,
        int Reactivate,
        int Skip,
        int Conflict,
        int Invalid);

    private sealed record ImportPlan(
        IReadOnlyList<ErpMasterDataSyncItem> ImportableItems,
        IReadOnlyList<ErpMasterDataSyncItem> KeepLocalItems);

    private sealed class MasterDataChangedAfterPreviewException : InvalidOperationException
    {
        public MasterDataChangedAfterPreviewException(
            ErpMasterDataType masterDataType,
            string? code,
            ErpMasterDataItemAction action,
            string message)
            : base(message)
        {
            MasterDataType = masterDataType;
            Code = code;
            Action = action;
        }

        public ErpMasterDataType MasterDataType { get; }
        public string? Code { get; }
        public ErpMasterDataItemAction Action { get; }
    }
}

file static class ErpMasterDataSyncExtensions
{
    public static bool HasValue(this string? value) => !string.IsNullOrWhiteSpace(value);

    public static IEnumerable<string> WhereNotEmpty(this IEnumerable<string?> values)
    {
        return values
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }
}
