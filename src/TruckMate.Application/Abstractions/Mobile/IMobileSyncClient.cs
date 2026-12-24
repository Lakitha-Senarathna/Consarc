using TruckMate.Application.DTOs.Mobile;

namespace TruckMate.Application.Abstractions.Mobile;

public interface IMobileSyncClient
{
    Task SyncTransactionAsync(MobileTransactionSyncDto dto, CancellationToken cancellationToken = default);
}