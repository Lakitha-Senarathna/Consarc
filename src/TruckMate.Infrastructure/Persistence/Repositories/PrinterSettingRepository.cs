using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class PrinterSettingRepository : IPrinterSettingRepository
{
    private readonly TruckMateDbContext _dbContext;

    public PrinterSettingRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<PrinterSetting?> GetAsync(CancellationToken cancellationToken = default)
    {
        var items = await _dbContext.Set<PrinterSetting>()
            .Take(2)
            .ToListAsync(cancellationToken);

        return items.Count switch
        {
            0 => null,
            1 => items[0],
            _ => throw new InvalidOperationException("Multiple printer setting rows were found. Resolve duplicate settings before continuing.")
        };
    }

    public async Task AddAsync(PrinterSetting entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Set<PrinterSetting>().AddAsync(entity, cancellationToken);
    }
}
