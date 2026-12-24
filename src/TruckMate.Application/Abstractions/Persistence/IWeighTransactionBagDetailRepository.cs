using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IWeighTransactionBagDetailRepository
{
    Task AddAsync(WeighTransactionBagDetail entity, CancellationToken cancellationToken = default);
    Task<WeighTransactionBagDetail?> GetByTransactionIdAsync(long transactionId, CancellationToken cancellationToken = default);
    Task<bool> ExistsForTransactionAsync(long transactionId, CancellationToken cancellationToken = default);
}
