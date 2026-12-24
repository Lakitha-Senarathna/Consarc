using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ICameraSettingRepository
{
    Task<IReadOnlyCollection<CameraSetting>> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<CameraSetting>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<CameraSetting?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task AddAsync(CameraSetting entity, CancellationToken cancellationToken = default);
    Task<int> CountActiveAsync(CancellationToken cancellationToken = default);
}