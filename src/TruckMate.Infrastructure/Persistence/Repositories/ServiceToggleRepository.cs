using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class ServiceToggleRepository : IServiceToggleRepository
{
    private readonly TruckMateDbContext _dbContext;

    public ServiceToggleRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<ServiceToggle?> GetByFeatureAsync(FeatureToggleType feature, CancellationToken cancellationToken = default)
    {
        return _dbContext.ServiceToggles.FirstOrDefaultAsync(x => x.Feature == feature, cancellationToken);
    }

    public async Task<IReadOnlyCollection<ServiceToggle>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.ServiceToggles
            .OrderBy(x => x.Feature)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(ServiceToggle entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.ServiceToggles.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountEnabledAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.ServiceToggles.CountAsync(x => x.IsEnabled, cancellationToken);
    }
}