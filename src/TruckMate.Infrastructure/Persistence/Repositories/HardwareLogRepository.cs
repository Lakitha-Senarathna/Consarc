using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class HardwareLogRepository : IHardwareLogRepository
{
    private readonly TruckMateDbContext _dbContext;

    public HardwareLogRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(HardwareLog entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.HardwareLogs.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountRecentFaultsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        return _dbContext.HardwareLogs.CountAsync(
            x => x.CreatedAtUtc >= sinceUtc
                && (x.ActionType == HardwareActionType.Faulted
                    || x.ActionType == HardwareActionType.ParseFailure
                    || x.ActionType == HardwareActionType.StaleReading
                    || x.ActionType == HardwareActionType.Degraded
                    || x.ActionType == HardwareActionType.Disconnected),
            cancellationToken);
    }

    public async Task<IReadOnlyCollection<HardwareLog>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        return await _dbContext.HardwareLogs
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(count)
            .ToListAsync(cancellationToken);
    }
}
