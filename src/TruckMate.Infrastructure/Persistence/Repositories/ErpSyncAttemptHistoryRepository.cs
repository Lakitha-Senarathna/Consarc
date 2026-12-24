using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class ErpSyncAttemptHistoryRepository : IErpSyncAttemptHistoryRepository
{
    private readonly TruckMateDbContext _dbContext;

    public ErpSyncAttemptHistoryRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ErpSyncAttemptHistory>> GetByOutboxIdAsync(
        long outboxId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.ErpSyncAttemptHistories
            .AsNoTracking()
            .Where(x => x.ErpSyncOutboxId == outboxId)
            .OrderByDescending(x => x.StartedAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(ErpSyncAttemptHistory entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _dbContext.ErpSyncAttemptHistories.AddAsync(entity, cancellationToken);
    }

    public Task<int> DeleteExpiredAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncAttemptHistories
            .Where(x => x.RetainUntilUtc <= utcNow)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
