using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class TransporterRepository : ITransporterRepository
{
    private readonly TruckMateDbContext _dbContext;

    public TransporterRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Transporter?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Transporters.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<Transporter?> GetByNormalizedNameAsync(string normalizedName, CancellationToken cancellationToken = default)
    {
        return _dbContext.Transporters.FirstOrDefaultAsync(x => x.NormalizedName == normalizedName, cancellationToken);
    }

    public async Task<IReadOnlyCollection<Transporter>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Transporters
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<Transporter>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Transporters
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Transporter entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Transporters.AddAsync(entity, cancellationToken);
    }
}


//using Microsoft.EntityFrameworkCore;
//using TruckMate.Application.Abstractions.Persistence;
//using TruckMate.Domain.Entities;

//namespace TruckMate.Infrastructure.Persistence.Repositories;

//public sealed class TransporterRepository : ITransporterRepository
//{
//    private readonly TruckMateDbContext _dbContext;

//    public TransporterRepository(TruckMateDbContext dbContext)
//    {
//        _dbContext = dbContext;
//    }

//    public Task<Transporter?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
//    {
//        return _dbContext.Transporters.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
//    }

//    public async Task<IReadOnlyCollection<Transporter>> GetActiveAsync(CancellationToken cancellationToken = default)
//    {
//        return await _dbContext.Transporters
//            .Where(x => x.IsActive)
//            .OrderBy(x => x.Name)
//            .ToListAsync(cancellationToken);
//    }

//    public async Task AddAsync(Transporter entity, CancellationToken cancellationToken = default)
//    {
//        await _dbContext.Transporters.AddAsync(entity, cancellationToken);
//    }
//}
