using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.MasterData.Services;

public sealed class VehicleAppService
{
    private readonly IVehicleRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public VehicleAppService(IVehicleRepository repository, IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<IReadOnlyCollection<VehicleDto>>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        var items = await _repository.GetActiveAsync(cancellationToken);
        return Result<IReadOnlyCollection<VehicleDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result> CreateAsync(
        string registrationNumber,
        int? transporterId,
        decimal? defaultTareWeight,
        decimal minAllowedWeight,
        decimal maxAllowedWeight,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = new Vehicle(
                registrationNumber,
                transporterId,
                defaultTareWeight,
                minAllowedWeight,
                maxAllowedWeight);

            await _repository.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }
}