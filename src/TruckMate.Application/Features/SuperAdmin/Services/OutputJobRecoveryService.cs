using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.SuperAdmin;
using TruckMate.Application.Printing;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.SuperAdmin.Services;

public sealed class OutputJobRecoveryService
{
    private readonly ITicketPrintJobRepository _ticketPrintJobRepository;
    private readonly IPdfGenerationJobRepository _pdfGenerationJobRepository;
    private readonly ISystemErrorReportRepository _systemErrorReportRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly IIndicatorAgent _indicatorAgent;
    private readonly IPrintService _printService;
    private readonly IPrinterSettingRepository _printerSettingRepository;
    private readonly IOperationalHealthProbe _healthProbe;
    private readonly IExceptionLogger _exceptionLogger;

    public OutputJobRecoveryService(
        ITicketPrintJobRepository ticketPrintJobRepository,
        IPdfGenerationJobRepository pdfGenerationJobRepository,
        ISystemErrorReportRepository systemErrorReportRepository,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        IIndicatorAgent indicatorAgent,
        IPrintService printService,
        IPrinterSettingRepository printerSettingRepository,
        IOperationalHealthProbe healthProbe,
        IExceptionLogger exceptionLogger)
    {
        _ticketPrintJobRepository = ticketPrintJobRepository;
        _pdfGenerationJobRepository = pdfGenerationJobRepository;
        _systemErrorReportRepository = systemErrorReportRepository;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _indicatorAgent = indicatorAgent;
        _printService = printService;
        _printerSettingRepository = printerSettingRepository;
        _healthProbe = healthProbe;
        _exceptionLogger = exceptionLogger;
    }

    public async Task<Result<IReadOnlyCollection<OutputJobDto>>> GetRecentFailuresAsync(
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var printJobs = await _ticketPrintJobRepository.GetRecentFailuresAsync(take, cancellationToken);
        var pdfJobs = await _pdfGenerationJobRepository.GetRecentFailuresAsync(take, cancellationToken);

        var items = printJobs
            .Select(x => new OutputJobDto
            {
                Id = x.Id,
                JobType = $"Ticket print: {x.Layout}",
                TransactionNumber = x.TransactionNumber,
                Status = x.Status,
                Attempts = x.Attempts,
                MaxAttempts = x.MaxAttempts,
                LastError = x.LastError,
                CreatedAtUtc = x.CreatedAtJobUtc,
                UpdatedAtUtc = x.UpdatedAtUtc
            })
            .Concat(pdfJobs.Select(x => new OutputJobDto
            {
                Id = x.Id,
                JobType = $"PDF: {x.VersionType}",
                TransactionNumber = x.TransactionNumber,
                Status = x.Status,
                Attempts = x.Attempts,
                MaxAttempts = x.MaxAttempts,
                LastError = x.LastError,
                CreatedAtUtc = x.CreatedAtJobUtc,
                UpdatedAtUtc = x.UpdatedAtUtc
            }))
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Take(take)
            .ToList();

        return Result<IReadOnlyCollection<OutputJobDto>>.Success(items);
    }

    public async Task<Result> RetryTicketPrintJobAsync(long jobId, CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        var job = await _ticketPrintJobRepository.GetByIdAsync(jobId, cancellationToken);
        if (job is null)
            return Result.Failure("Ticket print job not found.");

        try
        {
            job.ResetForRetry(DateTime.UtcNow);
            await AuditAsync("RetryTicketPrintJob", $"Queued ticket print job {jobId} for retry.", job.LastError, null, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogRecoveryFailureAsync(ex, nameof(RetryTicketPrintJobAsync), cancellationToken);
            return Result.Failure("Ticket print retry failed. The error was logged.");
        }
    }

    public async Task<Result> RetryPdfGenerationJobAsync(long jobId, CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        var job = await _pdfGenerationJobRepository.GetByIdAsync(jobId, cancellationToken);
        if (job is null)
            return Result.Failure("PDF generation job not found.");

        try
        {
            job.ResetForRetry(DateTime.UtcNow);
            await AuditAsync("RetryPdfGenerationJob", $"Queued PDF generation job {jobId} for retry.", job.LastError, null, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogRecoveryFailureAsync(ex, nameof(RetryPdfGenerationJobAsync), cancellationToken);
            return Result.Failure("PDF retry failed. The error was logged.");
        }
    }

    public async Task<Result> ReconnectIndicatorAsync(CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            await _indicatorAgent.StopAsync(cancellationToken);
            await _indicatorAgent.StartAsync(cancellationToken);
            await AuditAndCommitAsync("ReconnectIndicator", "Super Admin reconnected the indicator agent.", null, _indicatorAgent.CurrentState.StatusMessage, cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogRecoveryFailureAsync(ex, nameof(ReconnectIndicatorAsync), cancellationToken);
            return Result.Failure("Indicator reconnect failed. The error was logged.");
        }
    }

    public async Task<Result> ReloadIndicatorSettingsAsync(CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            await _indicatorAgent.ReloadAsync(cancellationToken);
            await AuditAndCommitAsync("ReloadIndicatorSettings", "Super Admin reloaded indicator settings.", null, _indicatorAgent.CurrentState.StatusMessage, cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogRecoveryFailureAsync(ex, nameof(ReloadIndicatorSettingsAsync), cancellationToken);
            return Result.Failure("Indicator settings reload failed. The error was logged.");
        }
    }

    public async Task<Result> TestPrinterAsync(CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        var printer = await _printerSettingRepository.GetAsync(cancellationToken);
        if (printer is null)
            return Result.Failure("Printer settings are missing.");

        try
        {
            await _printService.PrintTicketAsync(new TicketPrintRequest
            {
                Layout = TicketPrintLayout.SplitFirstPass,
                DocumentName = "TruckMate Printer Test",
                PreferredPrinterName = printer.PrinterName,
                CompanyName = "TruckMate",
                CompanyAddress = "Printer health check",
                TransactionNumber = $"TEST-{DateTime.UtcNow:yyyyMMddHHmmss}",
                DirectionText = "TEST",
                VehicleNumber = "TEST",
                DateTimeInText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                FirstWeightText = "0 kg",
                CopyTag = "SUPER ADMIN TEST"
            }, cancellationToken);

            await AuditAndCommitAsync("TestPrinter", $"Super Admin sent a printer test to {printer.PrinterName}.", null, printer.PrinterName, cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogRecoveryFailureAsync(ex, nameof(TestPrinterAsync), cancellationToken);
            return Result.Failure("Printer test failed. The error was logged.");
        }
    }

    public async Task<Result> ImportFallbackLogsAsync(CancellationToken cancellationToken = default)
    {
        var permission = EnsureSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            var logs = await _healthProbe.ImportFallbackLogsAsync(5, cancellationToken);
            if (logs.Count == 0)
                return Result.Success("No fallback log files were found.");

            foreach (var log in logs)
            {
                await _systemErrorReportRepository.AddAsync(new SystemErrorReport(
                    "Imported fallback log",
                    "A fallback log file was imported by Super Admin.",
                    log,
                    "FallbackLogImport",
                    ErrorSeverity.Warning,
                    DateTime.UtcNow), cancellationToken);
            }

            await AuditAsync("ImportFallbackLogs", $"Imported {logs.Count} fallback log file(s).", null, logs.Count.ToString(), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success($"Imported {logs.Count} fallback log file(s).");
        }
        catch (Exception ex)
        {
            await LogRecoveryFailureAsync(ex, nameof(ImportFallbackLogsAsync), cancellationToken);
            return Result.Failure("Fallback log import failed. The error was logged.");
        }
    }

    private Result EnsureSuperAdmin()
    {
        var user = _userContext.GetCurrentUser();
        return user.IsAuthenticated && user.RoleId == -1
            ? Result.Success()
            : Result.Failure("Only Super Admin can run dashboard recovery actions.");
    }

    private async Task AuditAndCommitAsync(
        string actionType,
        string description,
        string? oldValue,
        string? newValue,
        CancellationToken cancellationToken)
    {
        await AuditAsync(actionType, description, oldValue, newValue, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task AuditAsync(
        string actionType,
        string description,
        string? oldValue,
        string? newValue,
        CancellationToken cancellationToken)
    {
        var user = _userContext.GetCurrentUser();
        await _auditTrailRepository.AddAsync(new AuditTrail(
            user.UserId > 0 ? user.UserId : null,
            actionType,
            description,
            oldValue,
            newValue), cancellationToken);
    }

    private Task LogRecoveryFailureAsync(Exception exception, string methodName, CancellationToken cancellationToken)
    {
        return _exceptionLogger.LogAsync(
            exception,
            "Super Admin recovery action failed",
            methodName,
            new ExceptionLogContext { MethodName = methodName },
            cancellationToken);
    }
}
