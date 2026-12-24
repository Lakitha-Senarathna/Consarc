using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class CompanyProfileRepository : ICompanyProfileRepository
{
    private readonly TruckMateDbContext _dbContext;

    public CompanyProfileRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<CompanyProfile?> GetAsync(CancellationToken cancellationToken = default)
    {
        var items = await _dbContext.CompanyProfiles
            .Take(2)
            .ToListAsync(cancellationToken);

        return items.Count switch
        {
            0 => null,
            1 => items[0],
            _ => throw new InvalidOperationException("Multiple company profile rows were found. Resolve duplicate settings before continuing.")
        };
    }

    public async Task AddAsync(CompanyProfile entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _dbContext.CompanyProfiles.AddAsync(entity, cancellationToken);
    }
}