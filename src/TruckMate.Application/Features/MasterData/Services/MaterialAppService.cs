using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.MasterData.Services;

public sealed class MaterialAppService
{
    private readonly IMaterialRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TruckMate.Application.Abstractions.MasterData.IMasterDataLookupCache? _masterDataCache;

    public MaterialAppService(
        IMaterialRepository repository,
        IUnitOfWork unitOfWork,
        TruckMate.Application.Abstractions.MasterData.IMasterDataLookupCache? masterDataCache = null)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _masterDataCache = masterDataCache;
    }

    public async Task<Result<IReadOnlyCollection<MaterialDto>>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is not null)
        {
            await _masterDataCache.EnsureMaterialsLoadedAsync(cancellationToken);
            return Result<IReadOnlyCollection<MaterialDto>>.Success(
                _masterDataCache.GetMaterials(includeInactive: false)
                    .Select(x => new MaterialDto
                    {
                        Id = x.Id,
                        Code = x.Code,
                        Name = x.Name,
                        MaterialType = x.MaterialType,
                        Source = x.Source,
                        IsErpManaged = x.IsErpManaged,
                        IsActive = x.IsActive
                    })
                    .ToArray());
        }

        var items = await _repository.GetActiveAsync(cancellationToken);
        return Result<IReadOnlyCollection<MaterialDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result> CreateAsync(string name, string materialType, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = new Material(name, materialType);
            await _repository.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            if (_masterDataCache is not null)
            {
                try
                {
                    await _masterDataCache.RefreshMaterialsAsync(CancellationToken.None);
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
