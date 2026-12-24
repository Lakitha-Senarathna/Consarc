using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.MasterData.Services;

public sealed class TransporterAppService
{
    private readonly ITransporterRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public TransporterAppService(ITransporterRepository repository, IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<IReadOnlyCollection<TransporterDto>>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        var items = await _repository.GetActiveAsync(cancellationToken);
        return Result<IReadOnlyCollection<TransporterDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result> CreateAsync(string name, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = new Transporter(name);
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