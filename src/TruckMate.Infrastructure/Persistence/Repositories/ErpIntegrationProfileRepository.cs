using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class ErpIntegrationProfileRepository : IErpIntegrationProfileRepository
{
    private readonly TruckMateDbContext _dbContext;

    public ErpIntegrationProfileRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ErpIntegrationProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.ErpIntegrationProfiles
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public Task<ErpIntegrationProfile?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpIntegrationProfiles.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<ErpIntegrationProfile?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpIntegrationProfiles.FirstOrDefaultAsync(x => x.IsActive, cancellationToken);
    }

    public async Task AddAsync(ErpIntegrationProfile entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.ErpIntegrationProfiles.AddAsync(entity, cancellationToken);
    }
}
