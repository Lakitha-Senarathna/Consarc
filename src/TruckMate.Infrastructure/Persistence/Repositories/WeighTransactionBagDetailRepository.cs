using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class WeighTransactionBagDetailRepository : IWeighTransactionBagDetailRepository
{
    private readonly TruckMateDbContext _dbContext;

    public WeighTransactionBagDetailRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(WeighTransactionBagDetail entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await _dbContext.WeighTransactionBagDetails.AddAsync(entity, cancellationToken);
    }

    public Task<WeighTransactionBagDetail?> GetByTransactionIdAsync(long transactionId, CancellationToken cancellationToken = default)
    {
        return _dbContext.WeighTransactionBagDetails
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.WeighTransactionId == transactionId, cancellationToken);
    }

    public Task<bool> ExistsForTransactionAsync(long transactionId, CancellationToken cancellationToken = default)
    {
        return _dbContext.WeighTransactionBagDetails
            .AnyAsync(x => x.WeighTransactionId == transactionId, cancellationToken);
    }
}
