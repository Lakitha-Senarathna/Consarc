using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ISupplierRepository
{
    Task<Supplier?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Supplier?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<Supplier?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Supplier>> GetByNormalizedCodesAsync(IReadOnlyCollection<string> normalizedCodes, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Supplier>> GetErpManagedByExternalIdsAsync(IReadOnlyCollection<string> externalIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Supplier>> GetByNamesAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Supplier>> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Supplier>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Supplier entity, CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
}
