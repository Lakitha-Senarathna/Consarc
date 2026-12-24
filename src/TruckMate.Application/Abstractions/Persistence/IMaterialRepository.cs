using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IMaterialRepository
{
    Task<Material?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Material?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<Material?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Material>> GetByNormalizedCodesAsync(IReadOnlyCollection<string> normalizedCodes, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Material>> GetErpManagedByExternalIdsAsync(IReadOnlyCollection<string> externalIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Material>> GetByNamesAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Material>> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Material>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Material entity, CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
}
