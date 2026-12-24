using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IBagRepository
{
    Task<IReadOnlyCollection<Bag>> SearchAsync(string? searchText, bool includeInactive, CancellationToken cancellationToken = default);
    Task<Bag?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Bag?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<Bag?> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<bool> ExistsWithNormalizedCodeAsync(string normalizedCode, int? excludingId = null, CancellationToken cancellationToken = default);
    Task<bool> IsUsedInTransactionsAsync(int id, CancellationToken cancellationToken = default);
    Task<IReadOnlySet<int>> GetUsedBagIdsAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Bag entity, CancellationToken cancellationToken = default);
    void Remove(Bag entity);
}
