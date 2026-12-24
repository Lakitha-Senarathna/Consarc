using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Mobile;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Mobile;

public sealed class MobileSyncBackgroundService : BackgroundService
{
    private const string WorkerName = nameof(MobileSyncBackgroundService);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MobileSyncBackgroundService> _logger;
    private readonly IWorkerHealthRegistry _workerHealthRegistry;

    public MobileSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<MobileSyncBackgroundService> logger,
        IWorkerHealthRegistry workerHealthRegistry)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _workerHealthRegistry = workerHealthRegistry;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _workerHealthRegistry.MarkStarted(WorkerName, DateTime.UtcNow);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingAsync(stoppingToken);
                _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Mobile sync loop failed.");
                _workerHealthRegistry.MarkError(WorkerName, DateTime.UtcNow, ex);
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    private async Task ProcessPendingAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
        var client = scope.ServiceProvider.GetRequiredService<IMobileSyncClient>();
        var staleProcessingBefore = DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(5));

        var pending = await db.Set<Domain.Entities.MobileSyncOutbox>()
            .Where(x =>
                x.Status == "Pending"
                || x.Status == "Failed"
                || (x.Status == "Processing"
                    && (x.LastTriedAt == null || x.LastTriedAt <= staleProcessingBefore)))
            .OrderBy(x => x.CreatedAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        foreach (var item in pending)
        {
            _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow, item.TransactionNo);

            try
            {
                item.Status = "Processing";
                item.LastTriedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(cancellationToken);

                var dto = JsonSerializer.Deserialize<MobileTransactionSyncDto>(item.PayloadJson);
                if (dto is null)
                {
                    throw new InvalidOperationException("Outbox payload could not be deserialized.");
                }

                await client.SyncTransactionAsync(dto, cancellationToken);

                item.Status = "Synced";
                item.SyncedAt = DateTime.UtcNow;
                item.LastError = null;
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                item.Status = "Failed";
                item.RetryCount += 1;
                item.LastError = ex.Message;
                await db.SaveChangesAsync(cancellationToken);
            }
        }
    }
}


//using System.Text.Json;
//using Microsoft.EntityFrameworkCore;
//using Microsoft.Extensions.DependencyInjection;
//using Microsoft.Extensions.Hosting;
//using Microsoft.Extensions.Logging;
//using TruckMate.Application.Abstractions.Mobile;
//using TruckMate.Application.DTOs.Mobile;
//using TruckMate.Infrastructure.Persistence;

//namespace TruckMate.Infrastructure.Mobile;

//public sealed class MobileSyncBackgroundService : BackgroundService
//{
//    private readonly IServiceScopeFactory _scopeFactory;
//    private readonly ILogger<MobileSyncBackgroundService> _logger;

//    public MobileSyncBackgroundService(
//        IServiceScopeFactory scopeFactory,
//        ILogger<MobileSyncBackgroundService> logger)
//    {
//        _scopeFactory = scopeFactory;
//        _logger = logger;
//    }

//    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
//    {
//        while (!stoppingToken.IsCancellationRequested)
//        {
//            try
//            {
//                await ProcessPendingAsync(stoppingToken);
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex, "Mobile sync loop failed.");
//            }

//            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
//        }
//    }

//    private async Task ProcessPendingAsync(CancellationToken cancellationToken)
//    {
//        using var scope = _scopeFactory.CreateScope();
//        var db = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
//        var client = scope.ServiceProvider.GetRequiredService<IMobileSyncClient>();

//        var pending = await db.Set<Domain.Entities.MobileSyncOutbox>()
//            .Where(x => x.Status == "Pending" || x.Status == "Failed")
//            .OrderBy(x => x.CreatedAt)
//            .Take(20)
//            .ToListAsync(cancellationToken);

//        foreach (var item in pending)
//        {
//            try
//            {
//                item.Status = "Processing";
//                item.LastTriedAt = DateTime.UtcNow;
//                await db.SaveChangesAsync(cancellationToken);

//                var dto = JsonSerializer.Deserialize<MobileTransactionSyncDto>(item.PayloadJson);
//                if (dto is null)
//                {
//                    throw new InvalidOperationException("Outbox payload could not be deserialized.");
//                }

//                await client.SyncTransactionAsync(dto, cancellationToken);

//                item.Status = "Synced";
//                item.SyncedAt = DateTime.UtcNow;
//                item.LastError = null;
//                await db.SaveChangesAsync(cancellationToken);
//            }
//            catch (Exception ex)
//            {
//                item.Status = "Failed";
//                item.RetryCount += 1;
//                item.LastError = ex.Message;
//                await db.SaveChangesAsync(cancellationToken);
//            }
//        }
//    }
//}
