using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class DriverRepository : IDriverRepository
{
    private readonly TruckMateDbContext _dbContext;

    public DriverRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Driver?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Drivers.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyCollection<Driver>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Drivers
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Driver entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Drivers.AddAsync(entity, cancellationToken);
    }
}