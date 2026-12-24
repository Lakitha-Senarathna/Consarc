using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.MasterData.Services;

public sealed class SupplierAppService
{
    private readonly ISupplierRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TruckMate.Application.Abstractions.MasterData.IMasterDataLookupCache? _masterDataCache;

    public SupplierAppService(
        ISupplierRepository repository,
        IUnitOfWork unitOfWork,
        TruckMate.Application.Abstractions.MasterData.IMasterDataLookupCache? masterDataCache = null)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _masterDataCache = masterDataCache;
    }

    public async Task<Result<IReadOnlyCollection<SupplierDto>>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is not null)
        {
            await _masterDataCache.EnsureSuppliersLoadedAsync(cancellationToken);
            return Result<IReadOnlyCollection<SupplierDto>>.Success(
                _masterDataCache.GetSuppliers(includeInactive: false)
                    .Select(x => new SupplierDto
                    {
                        Id = x.Id,
                        Code = x.Code,
                        Name = x.Name,
                        Address = x.Address,
                        Contact = x.Contact,
                        Source = x.Source,
                        IsErpManaged = x.IsErpManaged,
                        IsActive = x.IsActive
                    })
                    .ToArray());
        }

        var items = await _repository.GetActiveAsync(cancellationToken);
        return Result<IReadOnlyCollection<SupplierDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result> CreateAsync(string name, string? address, string? contact, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = new Supplier(name, address, contact);
            await _repository.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            if (_masterDataCache is not null)
            {
                try
                {
                    await _masterDataCache.RefreshSuppliersAsync(CancellationToken.None);
                }
                catch (Exception cacheException)
                {
                    global::System.Diagnostics.Trace.TraceError(cacheException.ToString());
                }
            }
            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }
}
