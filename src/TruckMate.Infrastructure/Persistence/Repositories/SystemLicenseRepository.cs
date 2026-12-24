using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class SystemLicenseRepository : ISystemLicenseRepository
{
    private readonly TruckMateDbContext _dbContext;

    public SystemLicenseRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<SystemLicense?> GetAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.SystemLicenses.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddAsync(SystemLicense entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.SystemLicenses.AddAsync(entity, cancellationToken);
    }
}