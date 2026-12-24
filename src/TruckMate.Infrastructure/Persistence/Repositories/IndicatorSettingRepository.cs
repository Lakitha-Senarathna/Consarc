using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class IndicatorSettingRepository : IIndicatorSettingRepository
{
    private readonly TruckMateDbContext _dbContext;

    public IndicatorSettingRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IndicatorSetting?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await SingleOrDefaultAsync(
            _dbContext.Set<IndicatorSetting>().Where(x => x.IsEnabled),
            "Multiple active indicator setting rows were found.",
            cancellationToken);
    }

    public async Task<IndicatorSetting?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        return await SingleOrDefaultAsync(
            _dbContext.Set<IndicatorSetting>(),
            "Multiple indicator setting rows were found. Resolve duplicate settings before continuing.",
            cancellationToken);
    }

    public async Task<IndicatorSetting?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Set<IndicatorSetting>()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task SaveAsync(IndicatorSetting setting, CancellationToken cancellationToken = default)
    {
        if (setting.Id == 0)
            await AddAsync(setting, cancellationToken);
        else
            _dbContext.Set<IndicatorSetting>().Update(setting);
    }

    public async Task AddAsync(IndicatorSetting setting, CancellationToken cancellationToken = default)
    {
        await _dbContext.Set<IndicatorSetting>().AddAsync(setting, cancellationToken);
    }

    private static async Task<IndicatorSetting?> SingleOrDefaultAsync(
        IQueryable<IndicatorSetting> query,
        string duplicateMessage,
        CancellationToken cancellationToken)
    {
        var items = await query.Take(2).ToListAsync(cancellationToken);

        return items.Count switch
        {
            0 => null,
            1 => items[0],
            _ => throw new InvalidOperationException(duplicateMessage)
        };
    }
}
