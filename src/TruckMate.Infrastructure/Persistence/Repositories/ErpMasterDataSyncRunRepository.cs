using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class ErpMasterDataSyncRunRepository : IErpMasterDataSyncRunRepository
{
    private readonly TruckMateDbContext _dbContext;

    public ErpMasterDataSyncRunRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(ErpMasterDataSyncRun run, CancellationToken cancellationToken = default)
    {
        await _dbContext.ErpMasterDataSyncRuns.AddAsync(run, cancellationToken);
    }

    public Task<ErpMasterDataSyncRun?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpMasterDataSyncRuns.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<ErpMasterDataSyncRun?> GetByIdWithItemsAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpMasterDataSyncRuns
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<ErpMasterDataSyncRun>> SearchAsync(
        ErpMasterDataType? type,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ErpMasterDataSyncRuns.AsNoTracking().AsQueryable();

        if (type.HasValue)
            query = query.Where(x => x.MasterDataType == type.Value);

        if (fromUtc.HasValue)
            query = query.Where(x => x.StartedAtUtc >= fromUtc.Value);

        if (toUtc.HasValue)
            query = query.Where(x => x.StartedAtUtc <= toUtc.Value);

        return await query
            .OrderByDescending(x => x.StartedAtUtc)
            .Take(200)
            .ToListAsync(cancellationToken);
    }
}
