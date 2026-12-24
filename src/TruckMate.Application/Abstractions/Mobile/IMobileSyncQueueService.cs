using TruckMate.Application.DTOs.Mobile;

namespace TruckMate.Application.Abstractions.Mobile;

public interface IMobileSyncQueueService
{
    Task EnqueueAsync(MobileTransactionSyncDto dto, CancellationToken cancellationToken = default);
}