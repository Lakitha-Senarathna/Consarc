using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Mappings;
using TruckMate.Application.Printing;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Jobs;

public sealed class TicketPrintJobWorker : BackgroundService
{
    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PrintTimeout = TimeSpan.FromSeconds(20);
    private const string WorkerName = nameof(TicketPrintJobWorker);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IWorkerHealthRegistry _workerHealthRegistry;

    public TicketPrintJobWorker(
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
        var repository = scope.ServiceProvider.GetRequiredService<ITicketPrintJobRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        var now = dateTimeProvider.Now;
        var job = await repository.GetNextPendingAsync(now, stoppingToken);
        if (job is null)
            return false;

        _workerHealthRegistry.MarkHeartbeat(WorkerName, DateTime.UtcNow, job.TransactionNumber);

        global::System.Diagnostics.Trace.TraceInformation(
            "TruckMate.Printing | Ticket print job starting | JobId={0}, Transaction={1}, Layout={2}, Source={3}, Attempts={4}",
            job.Id,
            job.TransactionNumber,
            job.Layout,
            job.Source,
            job.Attempts);

        job.Start(dateTimeProvider.Now);
        await unitOfWork.SaveChangesAsync(stoppingToken);

        try
        {
            await ProcessAsync(scope.ServiceProvider, job, stoppingToken);

            job.Complete(dateTimeProvider.Now);
            await unitOfWork.SaveChangesAsync(stoppingToken);

            global::System.Diagnostics.Trace.TraceInformation(
                "TruckMate.Printing | Ticket print job completed | JobId={0}, Transaction={1}, Layout={2}, Source={3}",
                job.Id,
                job.TransactionNumber,
                job.Layout,
                job.Source);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            job.Fail(ex.Message, dateTimeProvider.Now, JobRetryPolicy.GetBackoffDelay(job.Attempts));
            await unitOfWork.SaveChangesAsync(CancellationToken.None);

            global::System.Diagnostics.Trace.TraceWarning(
                "TruckMate.Printing | Ticket print job failed | JobId={0}, Transaction={1}, Layout={2}, Source={3}, Attempts={4}, Error={5}",
                job.Id,
                job.TransactionNumber,
                job.Layout,
                job.Source,
                job.Attempts,
                ex.Message);
        }

        return true;
    }

    private static async Task ProcessAsync(
        IServiceProvider serviceProvider,
        TicketPrintJob job,
        CancellationToken stoppingToken)
    {
        var dbContext = serviceProvider.GetRequiredService<TruckMateDbContext>();
        var printService = serviceProvider.GetRequiredService<IPrintService>();

        var transaction = await dbContext.WeighTransactions
            .Include(x => x.BagDetail)
            .Include(x => x.BagLines)
            .Include(x => x.Remarks)
            .Include(x => x.Snapshots)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == job.WeighTransactionId, stoppingToken)
            ?? throw new InvalidOperationException($"Transaction '{job.TransactionNumber}' was not found.");

        if (transaction.Status == TransactionStatus.Cancelled)
            throw new InvalidOperationException($"Transaction '{transaction.TransactionNumber}' is cancelled.");

        var company = await dbContext.CompanyProfiles.FirstOrDefaultAsync(stoppingToken)
            ?? throw new InvalidOperationException("Company profile is not configured.");

        var request = await BuildPrintRequestAsync(
            dbContext,
            transaction,
            company,
            job,
            stoppingToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeoutCts.CancelAfter(PrintTimeout);

        await printService.PrintTicketAsync(request, timeoutCts.Token);

        if (job.Source == TicketPrintJobSource.AutoFirstWeight)
        {
            transaction.MarkFirstWeightPrinted();
        }
    }

    private static async Task<TicketPrintRequest> BuildPrintRequestAsync(
        TruckMateDbContext dbContext,
        WeighTransaction entity,
        CompanyProfile company,
        TicketPrintJob job,
        CancellationToken cancellationToken)
    {
        var dto = entity.ToDto();

        var printerSetting = await dbContext.PrinterSettings
            .FirstOrDefaultAsync(cancellationToken);

        var supplier = await dbContext.Suppliers
            .FirstOrDefaultAsync(x => x.Id == entity.SupplierId, cancellationToken);

        var material = await dbContext.Materials
            .FirstOrDefaultAsync(x => x.Id == entity.MaterialId, cancellationToken);

        var transporter = entity.TransporterId.HasValue
            ? await dbContext.Transporters.FirstOrDefaultAsync(x => x.Id == entity.TransporterId.Value, cancellationToken)
            : null;

        var operatorUser = entity.OperatorId > 0
            ? await dbContext.Users.FirstOrDefaultAsync(x => x.Id == entity.OperatorId, cancellationToken)
            : null;

        return TicketPrintRequestFactory.Create(
            dto,
            job.Layout,
            new TicketPrintContext(
                company.Name,
                company.Address,
                company.Contact,
                printerSetting?.PrinterName,
                entity.SupplierNameSnapshot ?? supplier?.Name ?? dto.SupplierId.ToString(),
                entity.MaterialNameSnapshot ?? material?.Name ?? dto.MaterialId.ToString(),
                transporter?.Name ?? dto.TransporterId?.ToString() ?? string.Empty,
                operatorUser?.Username ?? string.Empty,
                BuildCopyTag(job)));
    }

    //private static string BuildCopyTag(TicketPrintJob job)
    //{
    //    if (job.Source == TicketPrintJobSource.Reprint)
    //        return "Duplicate Copy";

    //    return job.Layout == TicketPrintLayout.SplitFirstPass
    //        ? "First Weight"
    //        : "Original";
    //}

    private static string BuildCopyTag(TicketPrintJob job)
    {
        return job.Source switch
        {
            TicketPrintJobSource.ReprintFirstWeight => "Duplicate Copy",
            TicketPrintJobSource.ReprintFinalTicket => "Duplicate Copy",

            TicketPrintJobSource.AutoFirstWeight => "First Weight",

            // Do not print "Final" word on normal final ticket
            TicketPrintJobSource.AutoFinalTicket => string.Empty,

            _ => string.Empty
        };
    }
}















//using Microsoft.EntityFrameworkCore;
//using Microsoft.Extensions.DependencyInjection;
//using Microsoft.Extensions.Hosting;
//using TruckMate.Application.Abstractions.Persistence;
//using TruckMate.Application.Abstractions.Printing;
//using TruckMate.Application.Mappings;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Entities;
//using TruckMate.Domain.Enums;
//using TruckMate.Infrastructure.Persistence;

//namespace TruckMate.Infrastructure.Jobs;

//public sealed class TicketPrintJobWorker : BackgroundService
//{
//    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(5);
//    private static readonly TimeSpan PrintTimeout = TimeSpan.FromSeconds(20);
//    private readonly IServiceScopeFactory _scopeFactory;

//    public TicketPrintJobWorker(IServiceScopeFactory scopeFactory)
//    {
//        _scopeFactory = scopeFactory;
//    }

//    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
//    {
//        while (!stoppingToken.IsCancellationRequested)
//        {
//            try
//            {
//                var processed = await TryProcessOneAsync(stoppingToken);
//                if (!processed)
//                    await Task.Delay(PollDelay, stoppingToken);
//            }
//            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
//            {
//                break;
//            }
//            catch
//            {
//                await Task.Delay(PollDelay, stoppingToken);
//            }
//        }
//    }

//    private async Task<bool> TryProcessOneAsync(CancellationToken stoppingToken)
//    {
//        using var scope = _scopeFactory.CreateScope();
//        var repository = scope.ServiceProvider.GetRequiredService<ITicketPrintJobRepository>();
//        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

//        var job = await repository.GetNextPendingAsync(DateTime.Now, stoppingToken);
//        if (job is null)
//            return false;

//        global::System.Diagnostics.Trace.TraceInformation(
//            "TruckMate.Printing | Ticket print job starting | JobId={0}, Transaction={1}, Layout={2}, Source={3}, Attempts={4}",
//            job.Id,
//            job.TransactionNumber,
//            job.Layout,
//            job.Source,
//            job.Attempts);

//        job.Start(DateTime.Now);
//        await unitOfWork.SaveChangesAsync(stoppingToken);

//        try
//        {
//            await ProcessAsync(scope.ServiceProvider, job, stoppingToken);
//            job.Complete(DateTime.Now);
//            await unitOfWork.SaveChangesAsync(stoppingToken);

//            global::System.Diagnostics.Trace.TraceInformation(
//                "TruckMate.Printing | Ticket print job completed | JobId={0}, Transaction={1}, Layout={2}, Source={3}",
//                job.Id,
//                job.TransactionNumber,
//                job.Layout,
//                job.Source);
//        }
//        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
//        {
//            job.Fail(ex.Message, DateTime.Now, JobRetryPolicy.GetBackoffDelay(job.Attempts));
//            await unitOfWork.SaveChangesAsync(CancellationToken.None);

//            global::System.Diagnostics.Trace.TraceWarning(
//                "TruckMate.Printing | Ticket print job failed | JobId={0}, Transaction={1}, Layout={2}, Source={3}, Attempts={4}, Error={5}",
//                job.Id,
//                job.TransactionNumber,
//                job.Layout,
//                job.Source,
//                job.Attempts,
//                ex.Message);
//        }

//        return true;
//    }

//    private static async Task ProcessAsync(
//        IServiceProvider serviceProvider,
//        TicketPrintJob job,
//        CancellationToken stoppingToken)
//    {
//        var dbContext = serviceProvider.GetRequiredService<TruckMateDbContext>();
//        var printService = serviceProvider.GetRequiredService<IPrintService>();

//        var transaction = await dbContext.WeighTransactions
//            .Include(x => x.Remarks)
//            .Include(x => x.Snapshots)
//            .FirstOrDefaultAsync(x => x.Id == job.WeighTransactionId, stoppingToken)
//            ?? throw new InvalidOperationException($"Transaction '{job.TransactionNumber}' was not found.");

//        if (transaction.Status == TransactionStatus.Cancelled)
//            throw new InvalidOperationException($"Transaction '{transaction.TransactionNumber}' is cancelled.");

//        var company = await dbContext.CompanyProfiles.FirstOrDefaultAsync(stoppingToken)
//            ?? throw new InvalidOperationException("Company profile is not configured.");

//        var request = await BuildPrintRequestAsync(dbContext, transaction, company, job.Layout, stoppingToken);

//        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
//        timeoutCts.CancelAfter(PrintTimeout);
//        await printService.PrintTicketAsync(request, timeoutCts.Token);

//        if (job.Source == TicketPrintJobSource.AutoFirstWeight)
//        {
//            transaction.MarkFirstWeightPrinted();
//        }
//    }

//    //private static async Task<TicketPrintRequest> BuildPrintRequestAsync(
//    //    TruckMateDbContext dbContext,
//    //    WeighTransaction entity,
//    //    CompanyProfile company,
//    //    TicketPrintLayout layout,
//    //    CancellationToken cancellationToken)
//    //{
//    //    var dto = entity.ToDto();
//    //    var printerSetting = await dbContext.PrinterSettings.FirstOrDefaultAsync(cancellationToken);
//    //    var supplier = await dbContext.Suppliers.FirstOrDefaultAsync(x => x.Id == entity.SupplierId, cancellationToken);
//    //    var material = await dbContext.Materials.FirstOrDefaultAsync(x => x.Id == entity.MaterialId, cancellationToken);
//    //    var transporter = entity.TransporterId.HasValue
//    //        ? await dbContext.Transporters.FirstOrDefaultAsync(x => x.Id == entity.TransporterId.Value, cancellationToken)
//    //        : null;

//    //    return new TicketPrintRequest
//    //    {
//    //        Layout = layout,
//    //        DocumentName = entity.TransactionNumber,
//    //        PreferredPrinterName = printerSetting?.PrinterName,

//    //        CompanyName = company.Name,
//    //        CompanyAddress = company.Address,
//    //        CompanyContact = company.Contact,

//    //        TransactionNumber = entity.TransactionNumber,
//    //        DirectionText = dto.DirectionType.ToString(),

//    //        Supplier = supplier?.Name ?? dto.SupplierId.ToString(),
//    //        VehicleNumber = dto.VehicleNumber,
//    //        Material = material?.Name ?? dto.MaterialId.ToString(),
//    //        Transporter = transporter?.Name ?? dto.TransporterId?.ToString() ?? "",
//    //        Driver = dto.DriverName ?? "",

//    //        DateTimeInText = dto.FirstWeightDateTimeUtc.ToString("dd/MM/yyyy HH:mm"),
//    //        DateTimeOutText = dto.SecondWeightDateTimeUtc?.ToString("dd/MM/yyyy HH:mm") ?? "",

//    //        FirstWeightText = dto.FirstWeight.ToString("N0"),
//    //        SecondWeightText = dto.SecondWeight?.ToString("N0") ?? "",
//    //        NetWeightText = dto.NetWeight?.ToString("N0") ?? "",

//    //        Remark = string.Join(", ", dto.Remarks.Select(r => r.Text)),
//    //        CopyTag = jobCopyTag(layout)
//    //    };
//    //}

//    private static async Task<TicketPrintRequest> BuildPrintRequestAsync(
//    TruckMateDbContext dbContext,
//    WeighTransaction entity,
//    CompanyProfile company,
//    TicketPrintLayout layout,
//    CancellationToken cancellationToken)
//    {
//        var dto = entity.ToDto();

//        var printerSetting = await dbContext.PrinterSettings.FirstOrDefaultAsync(cancellationToken);
//        var supplier = await dbContext.Suppliers.FirstOrDefaultAsync(x => x.Id == entity.SupplierId, cancellationToken);
//        var material = await dbContext.Materials.FirstOrDefaultAsync(x => x.Id == entity.MaterialId, cancellationToken);
//        var transporter = entity.TransporterId.HasValue
//            ? await dbContext.Transporters.FirstOrDefaultAsync(x => x.Id == entity.TransporterId.Value, cancellationToken)
//            : null;

//        var firstRemark = dto.Remarks
//            .OrderBy(x => x.CreatedAtUtc)
//            .FirstOrDefault(x => x.IsInitial)?.Text ?? string.Empty;

//        var secondRemark = dto.Remarks
//            .OrderByDescending(x => x.CreatedAtUtc)
//            .FirstOrDefault(x => !x.IsInitial)?.Text ?? string.Empty;

//        return new TicketPrintRequest
//        {
//            Layout = layout,
//            DocumentName = entity.TransactionNumber,
//            PreferredPrinterName = printerSetting?.PrinterName,

//            CompanyName = company.Name,
//            CompanyAddress = company.Address,
//            CompanyContact = company.Contact,

//            TransactionNumber = entity.TransactionNumber,
//            DirectionText = dto.DirectionType == DirectionType.GR ? "IN" : "OUT",
//            DirectionSubType = dto.DirectionOptionName ?? string.Empty,

//            Supplier = supplier?.Name ?? dto.SupplierId.ToString(),
//            VehicleNumber = dto.VehicleNumber,
//            Material = material?.Name ?? dto.MaterialId.ToString(),
//            Transporter = transporter?.Name ?? dto.TransporterId?.ToString() ?? string.Empty,
//            Driver = dto.DriverName ?? string.Empty,

//            DateTimeInText = dto.FirstWeightDateTimeUtc.ToString("dd/MM/yyyy HH:mm"),
//            DateTimeOutText = dto.SecondWeightDateTimeUtc?.ToString("dd/MM/yyyy HH:mm") ?? string.Empty,

//            FirstWeightText = dto.FirstWeight.ToString("N0"),
//            SecondWeightText = dto.SecondWeight?.ToString("N0") ?? string.Empty,
//            NetWeightText = dto.NetWeight?.ToString("N0") ?? string.Empty,

//            FirstWeightRemark = firstRemark,
//            SecondWeightRemark = secondRemark,
//            Remark = string.Join(", ", dto.Remarks.Select(r => r.Text)),

//            CopyTag = JobCopyTag(layout)
//        };
//    }

//    private static string JobCopyTag(TicketPrintLayout layout)
//    {
//        return layout == TicketPrintLayout.SplitFirstPass ? "First Weight" : "Final";
//    }
//}
