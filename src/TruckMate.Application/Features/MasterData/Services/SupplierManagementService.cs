using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.MasterData.Services;

public sealed class SupplierManagementService
{
    private readonly ISupplierRepository _supplierRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly IUserContext _userContext;
    private readonly IMasterDataLookupCache? _masterDataCache;

    public SupplierManagementService(
        ISupplierRepository supplierRepository,
        IUnitOfWork unitOfWork,
        IExceptionLogger exceptionLogger,
        IUserContext userContext,
        IMasterDataLookupCache? masterDataCache = null)
    {
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));
        _supplierRepository = supplierRepository;
        _unitOfWork = unitOfWork;
        _exceptionLogger = exceptionLogger;
        _masterDataCache = masterDataCache;
    }

    public async Task<Result<IReadOnlyCollection<SupplierDto>>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is not null)
        {
            await _masterDataCache.EnsureSuppliersLoadedAsync(cancellationToken);
            return Result<IReadOnlyCollection<SupplierDto>>.Success(
                _masterDataCache.GetSuppliers().Select(ToDto).ToArray());
        }

        var items = await _supplierRepository.GetAllAsync(cancellationToken);
        return Result<IReadOnlyCollection<SupplierDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result<IReadOnlyCollection<SupplierDto>>> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is null)
            return await GetAllAsync(cancellationToken);

        try
        {
            await _masterDataCache.RefreshSuppliersAsync(cancellationToken);
            return Result<IReadOnlyCollection<SupplierDto>>.Success(
                _masterDataCache.GetSuppliers().Select(ToDto).ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogCacheRefreshFailureAsync(ex, nameof(RefreshAsync));
            return Result<IReadOnlyCollection<SupplierDto>>.Failure(
                "Suppliers could not be refreshed. The last successfully loaded data was kept.");
        }
    }

    public async Task<Result> CreateAsync(
        string code,
        string name,
        string? address,
        string? contact,
        bool isActive = true,
        CancellationToken cancellationToken = default)
    {
        // Master-data management is an Admin/Super Admin function; Operators create suppliers only through First Weight.
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        try
        {
            var normalizedCode = NormalizeRequired(code, "Supplier code is required.");
            var normalizedName = NormalizeRequiredName(name);
            var existingCode = await _supplierRepository.GetByCodeAsync(normalizedCode, cancellationToken);
            if (existingCode is not null)
                return Result.Failure("A supplier with this code already exists.");

            var existing = await _supplierRepository.GetByNameAsync(normalizedName, cancellationToken);
            if (existing is not null)
                return Result.Failure("A supplier with this name already exists.");

            var entity = Supplier.CreateLocal(normalizedCode, normalizedName, address, contact);
            if (!isActive)
                entity.Deactivate();

            await _supplierRepository.AddAsync(entity, cancellationToken);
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
            return Result.Failure("Supplier could not be created. The error was logged.");
        }
    }

    public async Task<Result> UpdateAsync(
        int id,
        string code,
        string name,
        string? address,
        string? contact,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        try
        {
            var normalizedCode = NormalizeRequired(code, "Supplier code is required.");
            var normalizedName = NormalizeRequiredName(name);
            var duplicateCode = await _supplierRepository.GetByCodeAsync(normalizedCode, cancellationToken);
            if (duplicateCode is not null && duplicateCode.Id != id)
                return Result.Failure("A supplier with this code already exists.");

            var duplicate = await _supplierRepository.GetByNameAsync(normalizedName, cancellationToken);
            if (duplicate is not null && duplicate.Id != id)
                return Result.Failure("A supplier with this name already exists.");

            var entity = await _supplierRepository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
                return Result.Failure("Supplier not found.");

            if (entity.IsErpManaged)
                return Result.Failure("ERP-managed suppliers must be updated through ERP synchronization.");

            entity.UpdateLocal(normalizedCode, normalizedName, address, contact);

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
            return Result.Failure("Supplier could not be updated. The error was logged.");
        }
    }

    private async Task LogFailureAsync(Exception exception, string methodName, string? name, int? id)
    {
        try
        {
            await _exceptionLogger.LogAsync(
                exception,
                "Supplier master-data save failed",
                methodName,
                new ExceptionLogContext { MethodName = methodName }
                    .Add("SupplierId", id)
                    .Add("SupplierName", name),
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
            await _masterDataCache.RefreshSuppliersAsync(CancellationToken.None);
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
                "Supplier cache refresh failed after persistence",
                methodName,
                new ExceptionLogContext { MethodName = methodName },
                CancellationToken.None);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private static SupplierDto ToDto(SupplierLookupDto item) => new()
    {
        Id = item.Id,
        Code = item.Code,
        Name = item.Name,
        Address = item.Address,
        Contact = item.Contact,
        Source = item.Source,
        IsErpManaged = item.IsErpManaged,
        IsActive = item.IsActive
    };

    private static string NormalizeRequiredName(string? value)
    {
        return TruckMate.Domain.Services.MasterDataNormalizer.NormalizeName(
            NormalizeRequired(value, "Supplier name is required."));
    }

    private static string NormalizeRequired(string? value, string error)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException(error, nameof(value));

        return value.Trim();
    }
}
