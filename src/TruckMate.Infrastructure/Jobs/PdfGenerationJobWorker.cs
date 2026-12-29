using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TruckMate.Application.Abstractions.Files;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Jobs;

public sealed class PdfGenerationJobWorker : BackgroundService
{
    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PdfTimeout = TimeSpan.FromSeconds(30);
    private const string WorkerName = nameof(PdfGenerationJobWorker);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IWorkerHealthRegistry _workerHealthRegistry;

    public PdfGenerationJobWorker(
        IServiceScopeFactory scopeFactory,
        IWorkerHealthRegistry workerHealthRegistry)
    {
        _scopeFactory = scopeFactory;
        _workerHealthRegistry = workerHealthRegistry;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _workerHealthRegistry.MarkStarted(WorkerName, DateTime.UtcNow);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await TryProcessOneAsync(stoppingToken);
                _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow);
                if (!processed)
                    await Task.Delay(PollDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _workerHealthRegistry.MarkError(WorkerName, DateTime.UtcNow, ex);
                await Task.Delay(PollDelay, stoppingToken);
            }
        }
    }

    private async Task<bool> TryProcessOneAsync(CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPdfGenerationJobRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        var job = await repository.GetNextPendingAsync(dateTimeProvider.Now, stoppingToken);
        if (job is null)
            return false;

        _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow, job.TransactionNumber);

        job.Start(dateTimeProvider.Now);
        await unitOfWork.SaveChangesAsync(stoppingToken);

        try
        {
            await ProcessAsync(scope.ServiceProvider, job, stoppingToken);
            await unitOfWork.SaveChangesAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            job.Fail(ex.Message, dateTimeProvider.Now, JobRetryPolicy.GetBackoffDelay(job.Attempts));
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }

        return true;
    }

    private static async Task ProcessAsync(
        IServiceProvider serviceProvider,
        PdfGenerationJob job,
        CancellationToken stoppingToken)
    {
        var dbContext = serviceProvider.GetRequiredService<TruckMateDbContext>();
        var pdfGenerator = serviceProvider.GetRequiredService<IPdfGenerator>();
        var fileStorage = serviceProvider.GetRequiredService<IFileStorage>();
        var filePathProvider = serviceProvider.GetRequiredService<IFilePathProvider>();
        var dateTimeProvider = serviceProvider.GetRequiredService<IDateTimeProvider>();

        var transaction = await dbContext.WeighTransactions
            .Include(x => x.BagDetail)
            .Include(x => x.BagLines)
            .Include(x => x.Remarks)
            .Include(x => x.Snapshots)
            .Include(x => x.PdfLogs)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == job.WeighTransactionId, stoppingToken)
            ?? throw new InvalidOperationException($"Transaction '{job.TransactionNumber}' was not found.");

        if (transaction.Status == TransactionStatus.Cancelled)
            throw new InvalidOperationException($"Transaction '{transaction.TransactionNumber}' is cancelled.");

        if (job.VersionType == PdfVersionType.FinalTicket && transaction.Status != TransactionStatus.Completed)
            throw new InvalidOperationException("Final ticket PDF requires a completed transaction.");

        var company = await dbContext.CompanyProfiles.FirstOrDefaultAsync(stoppingToken)
            ?? throw new InvalidOperationException("Company profile is not configured.");

        var supplierName = await dbContext.Suppliers
            .Where(x => x.Id == transaction.SupplierId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(stoppingToken);

        var materialName = await dbContext.Materials
            .Where(x => x.Id == transaction.MaterialId)
            .Select(x => x.Name)
            .FirstOrDefaultAsync(stoppingToken);

        var transporterName = transaction.TransporterId.HasValue
            ? await dbContext.Transporters
                .Where(x => x.Id == transaction.TransporterId.Value)
                .Select(x => x.Name)
                .FirstOrDefaultAsync(stoppingToken)
            : null;

        var operatorName = transaction.OperatorId > 0
            ? await dbContext.Users
                .Where(x => x.Id == transaction.OperatorId)
                .Select(x => x.Username)
                .FirstOrDefaultAsync(stoppingToken)
            : null;

        var transactionDto = transaction.ToDto(
            supplierName,
            materialName,
            transporterName,
            operatorName);

        var snapshotPaths = SelectSnapshotPaths(transaction, job.VersionType);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeoutCts.CancelAfter(PdfTimeout);

        var pdfBytes = job.VersionType == PdfVersionType.FirstWeightSlip
            ? await pdfGenerator.GenerateFirstWeightPdfAsync(
                new FirstWeightPdfModel
                {
                    CompanyProfile = company.ToDto(),
                    Transaction = transactionDto,
                    SnapshotPaths = snapshotPaths
                },
                timeoutCts.Token)
            : await pdfGenerator.GenerateFinalWeightPdfAsync(
                new FinalWeightPdfModel
                {
                    CompanyProfile = company.ToDto(),
                    Transaction = transactionDto,
                    SnapshotPaths = snapshotPaths
                },
                timeoutCts.Token);

        var now = dateTimeProvider.Now;
        var finalPath = filePathProvider.BuildPdfPath(transaction.TransactionNumber, job.VersionType, now);
        var tempPath = $"{finalPath}.{Guid.NewGuid():N}.tmp";

        await fileStorage.SaveFileAsync(tempPath, pdfBytes, timeoutCts.Token);

        try
        {
            transaction.AddPdfLog(new PdfLog(finalPath, job.VersionType, now));
            await dbContext.SaveChangesAsync(timeoutCts.Token);

            await fileStorage.MoveFileAsync(tempPath, finalPath, overwrite: true, timeoutCts.Token);

            job.Complete(finalPath, dateTimeProvider.Now);
        }
        catch
        {
            await fileStorage.DeleteIfExistsAsync(tempPath, CancellationToken.None);
            throw;
        }
    }

    internal static string[] SelectSnapshotPaths(WeighTransaction transaction, PdfVersionType versionType)
    {
        var targetStage = versionType == PdfVersionType.FirstWeightSlip
            ? WeighStage.FirstWeight
            : WeighStage.SecondWeight;

        return transaction.Snapshots
            .Where(x => x.WeighStage == targetStage)
            .SelectMany(x => new[] { x.Cam1ImagePath, x.Cam2ImagePath, x.Cam3ImagePath, x.Cam4ImagePath })
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .ToArray();
    }
}
