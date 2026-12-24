using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IServiceToggleRepository
{
    Task<ServiceToggle?> GetByFeatureAsync(FeatureToggleType feature, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<ServiceToggle>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(ServiceToggle entity, CancellationToken cancellationToken = default);
    Task<int> CountEnabledAsync(CancellationToken cancellationToken = default);
}