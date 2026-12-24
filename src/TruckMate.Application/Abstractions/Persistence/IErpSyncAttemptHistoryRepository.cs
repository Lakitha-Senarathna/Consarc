using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IErpSyncAttemptHistoryRepository
{
    Task<IReadOnlyList<ErpSyncAttemptHistory>> GetByOutboxIdAsync(long outboxId, CancellationToken cancellationToken = default);
    Task AddAsync(ErpSyncAttemptHistory entity, CancellationToken cancellationToken = default);
    Task<int> DeleteExpiredAsync(DateTime utcNow, CancellationToken cancellationToken = default);
}
