using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.DTOs.Mobile;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Mobile;

public sealed class MobileSyncQueueService : IMobileSyncQueueService
{
    private readonly TruckMateDbContext _dbContext;

    public MobileSyncQueueService(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task EnqueueAsync(MobileTransactionSyncDto dto, CancellationToken cancellationToken = default)
    {
        var entity = new Domain.Entities.MobileSyncOutbox
        {
            TransactionNo = dto.TransactionNo,
            OperationType = "InsertOrUpdate",
            PayloadJson = JsonSerializer.Serialize(dto),
            Status = "Pending",
            RetryCount = 0,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.Set<Domain.Entities.MobileSyncOutbox>().Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}