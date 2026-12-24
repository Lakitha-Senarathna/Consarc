using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.Erp.Services;

public interface IErpOutboxService
{
    Task<bool> QueueCompletedTransactionAsync(
        WeighTransaction transaction,
        WeighTransactionBagDetail bagDetail,
        CancellationToken cancellationToken = default);
}
