using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class SuperAdminAccessStateRepository : ISuperAdminAccessStateRepository
{
    private readonly TruckMateDbContext _dbContext;

    public SuperAdminAccessStateRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<SuperAdminAccessState?> GetAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.SuperAdminAccessStates.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddAsync(SuperAdminAccessState entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.SuperAdminAccessStates.AddAsync(entity, cancellationToken);
    }
}