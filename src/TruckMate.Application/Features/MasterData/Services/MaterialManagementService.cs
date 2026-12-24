using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.MasterData.Services;

public sealed class MaterialManagementService
{
    private readonly IMaterialRepository _materialRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly IUserContext _userContext;
    private readonly IMasterDataLookupCache? _masterDataCache;

    public MaterialManagementService(
        IMaterialRepository materialRepository,
        IUnitOfWork unitOfWork,
        IExceptionLogger exceptionLogger,
        IUserContext userContext,
        IMasterDataLookupCache? masterDataCache = null)
    {
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));
        _materialRepository = materialRepository;
        _unitOfWork = unitOfWork;
        _exceptionLogger = exceptionLogger;
        _masterDataCache = masterDataCache;
    }

    public async Task<Result<IReadOnlyCollection<MaterialDto>>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is not null)
        {
            await _masterDataCache.EnsureMaterialsLoadedAsync(cancellationToken);
            return Result<IReadOnlyCollection<MaterialDto>>.Success(
                _masterDataCache.GetMaterials().Select(ToDto).ToArray());
        }

        var items = await _materialRepository.GetAllAsync(cancellationToken);
        return Result<IReadOnlyCollection<MaterialDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result<IReadOnlyCollection<MaterialDto>>> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is null)
            return await GetAllAsync(cancellationToken);

        try
        {
            await _masterDataCache.RefreshMaterialsAsync(cancellationToken);
            return Result<IReadOnlyCollection<MaterialDto>>.Success(
                _masterDataCache.GetMaterials().Select(ToDto).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogCacheRefreshFailureAsync(ex, nameof(RefreshAsync));
            return Result<IReadOnlyCollection<MaterialDto>>.Failure(
                "Materials could not be refreshed. The last successfully loaded data was kept.");
        }
    }

    public async Task<Result> CreateAsync(
        string code,
        string name,
        string materialType,
        bool isActive = true,
        CancellationToken cancellationToken = default)
    {
        // Master-data management is an Admin/Super Admin function; Operators create materials only through First Weight.
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        try
        {
            var normalizedCode = NormalizeRequired(code, "Material code is required.");
            var normalizedName = TruckMate.Domain.Services.MasterDataNormalizer.NormalizeName(
                NormalizeRequired(name, "Material name is required."));
            var normalizedType = NormalizeRequired(materialType, "Material type is required.");
            var existingCode = await _materialRepository.GetByCodeAsync(normalizedCode, cancellationToken);
            if (existingCode is not null)
                return Result.Failure("A material with this code already exists.");

            var existing = await _materialRepository.GetByNameAsync(normalizedName, cancellationToken);
            if (existing is not null)
                return Result.Failure("A material with this name already exists.");

            var entity = Material.CreateLocal(normalizedCode, normalizedName, normalizedType);
            if (!isActive)
                entity.Deactivate();

            await _materialRepository.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await RefreshCacheAfterCommitAsync(nameof(CreateAsync));
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(CreateAsync), name, null);
            return Result.Failure("Material could not be created. The error was logged.");
        }
    }

    public async Task<Result> UpdateAsync(
        int id,
        string code,
        string name,
        string materialType,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        try
        {
            var normalizedCode = NormalizeRequired(code, "Material code is required.");
            var normalizedName = TruckMate.Domain.Services.MasterDataNormalizer.NormalizeName(
                NormalizeRequired(name, "Material name is required."));
            var normalizedType = NormalizeRequired(materialType, "Material type is required.");
            var duplicateCode = await _materialRepository.GetByCodeAsync(normalizedCode, cancellationToken);
            if (duplicateCode is not null && duplicateCode.Id != id)
                return Result.Failure("A material with this code already exists.");

            var duplicate = await _materialRepository.GetByNameAsync(normalizedName, cancellationToken);
            if (duplicate is not null && duplicate.Id != id)
                return Result.Failure("A material with this name already exists.");

            var entity = await _materialRepository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
                return Result.Failure("Material not found.");

            if (entity.IsErpManaged)
                return Result.Failure("ERP-managed materials must be updated through ERP synchronization.");

            entity.UpdateLocal(normalizedCode, normalizedName, normalizedType);

            if (isActive)
                entity.Activate();
            else
                entity.Deactivate();

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await RefreshCacheAfterCommitAsync(nameof(UpdateAsync));
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(UpdateAsync), name, id);
            return Result.Failure("Material could not be updated. The error was logged.");
        }
    }

    private async Task LogFailureAsync(Exception exception, string methodName, string? name, int? id)
    {
        try
        {
            await _exceptionLogger.LogAsync(
                exception,
                "Material master-data save failed",
                methodName,
                new ExceptionLogContext { MethodName = methodName }
                    .Add("MaterialId", id)
                    .Add("MaterialName", name),
                CancellationToken.None);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private async Task RefreshCacheAfterCommitAsync(string methodName)
    {
        if (_masterDataCache is null)
            return;

        try
        {
            await _masterDataCache.RefreshMaterialsAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            await LogCacheRefreshFailureAsync(ex, methodName);
        }
    }

    private async Task LogCacheRefreshFailureAsync(Exception exception, string methodName)
    {
        try
        {
            await _exceptionLogger.LogAsync(
                exception,
                "Material cache refresh failed after persistence",
                methodName,
                new ExceptionLogContext { MethodName = methodName },
                CancellationToken.None);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private static MaterialDto ToDto(MaterialLookupDto item) => new()
    {
        Id = item.Id,
        Code = item.Code,
        Name = item.Name,
        MaterialType = item.MaterialType,
        Source = item.Source,
        IsErpManaged = item.IsErpManaged,
        IsActive = item.IsActive
    };

    private static string NormalizeRequired(string? value, string error)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException(error, nameof(value));

        return value.Trim();
    }
}
