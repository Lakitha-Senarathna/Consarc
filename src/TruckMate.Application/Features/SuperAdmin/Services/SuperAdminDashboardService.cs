using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Audit;
using TruckMate.Application.DTOs.SuperAdmin;
using TruckMate.Application.DTOs.System;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.SuperAdmin.Services;

public sealed class SuperAdminDashboardService
{
    private readonly ISystemLicenseRepository _licenseRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IMaterialRepository _materialRepository;
    private readonly ICameraSettingRepository _cameraSettingRepository;
    private readonly IServiceToggleRepository _serviceToggleRepository;
    private readonly IIndicatorSettingRepository _indicatorSettingRepository;
    private readonly IBugReportRepository _bugReportRepository;
    private readonly ISystemErrorReportRepository _systemErrorReportRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly ITicketPrintJobRepository _ticketPrintJobRepository;
    private readonly IPdfGenerationJobRepository _pdfGenerationJobRepository;
    private readonly IHardwareLogRepository _hardwareLogRepository;
    private readonly IOperationalHealthProbe _healthProbe;
    private readonly IIndicatorAgent _indicatorAgent;
    private readonly IExceptionLogger _exceptionLogger;

    public SuperAdminDashboardService(
        ISystemLicenseRepository licenseRepository,
        IUserRepository userRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        ICameraSettingRepository cameraSettingRepository,
        IServiceToggleRepository serviceToggleRepository,
        IIndicatorSettingRepository indicatorSettingRepository,
        IBugReportRepository bugReportRepository,
        ISystemErrorReportRepository systemErrorReportRepository,
        IAuditTrailRepository auditTrailRepository,
        ITicketPrintJobRepository ticketPrintJobRepository,
        IPdfGenerationJobRepository pdfGenerationJobRepository,
        IHardwareLogRepository hardwareLogRepository,
        IOperationalHealthProbe healthProbe,
        IIndicatorAgent indicatorAgent,
        IExceptionLogger exceptionLogger)
    {
        _licenseRepository = licenseRepository;
        _userRepository = userRepository;
        _supplierRepository = supplierRepository;
        _materialRepository = materialRepository;
        _cameraSettingRepository = cameraSettingRepository;
        _serviceToggleRepository = serviceToggleRepository;
        _indicatorSettingRepository = indicatorSettingRepository;
        _bugReportRepository = bugReportRepository;
        _systemErrorReportRepository = systemErrorReportRepository;
        _auditTrailRepository = auditTrailRepository;
        _ticketPrintJobRepository = ticketPrintJobRepository;
        _pdfGenerationJobRepository = pdfGenerationJobRepository;
        _hardwareLogRepository = hardwareLogRepository;
        _healthProbe = healthProbe;
        _indicatorAgent = indicatorAgent;
        _exceptionLogger = exceptionLogger;
    }

    public async Task<Result<SuperAdminDashboardDto>> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var utcNow = DateTime.UtcNow;

            var license = await _licenseRepository.GetAsync(cancellationToken);
            var totalUsers = await _userRepository.CountAsync(cancellationToken);
            var totalSuppliers = await _supplierRepository.CountAsync(cancellationToken);
            var totalMaterials = await _materialRepository.CountAsync(cancellationToken);
            var activeCameras = await _cameraSettingRepository.CountActiveAsync(cancellationToken);
            var enabledFeatures = await _serviceToggleRepository.CountEnabledAsync(cancellationToken);
            var indicatorConfigured = await _indicatorSettingRepository.GetCurrentAsync(cancellationToken) is not null;
            var openBugReports = await _bugReportRepository.CountByStatusAsync(BugReportStatus.Open, cancellationToken);
            var unresolvedSystemErrors = await _systemErrorReportRepository.CountUnresolvedAsync(cancellationToken);
            var criticalSystemErrors = await _systemErrorReportRepository.CountUnresolvedBySeverityAsync(ErrorSeverity.Critical, cancellationToken);
            var latestSystemError = await _systemErrorReportRepository.GetLatestUnresolvedAsync(cancellationToken);
            var failedTicketPrintJobs = await _ticketPrintJobRepository.CountByStatusAsync(OutputJobStatus.Failed, cancellationToken);
            var failedPdfGenerationJobs = await _pdfGenerationJobRepository.CountByStatusAsync(OutputJobStatus.Failed, cancellationToken);
            var pendingTicketPrintJobs = await _ticketPrintJobRepository.CountByStatusAsync(OutputJobStatus.Pending, cancellationToken);
            var pendingPdfGenerationJobs = await _pdfGenerationJobRepository.CountByStatusAsync(OutputJobStatus.Pending, cancellationToken);
            var latestFailedPrintJob = await _ticketPrintJobRepository.GetLatestByStatusAsync(OutputJobStatus.Failed, cancellationToken);
            var latestFailedPdfJob = await _pdfGenerationJobRepository.GetLatestByStatusAsync(OutputJobStatus.Failed, cancellationToken);
            var recentHardwareFaults = await _hardwareLogRepository.CountRecentFaultsAsync(utcNow.AddHours(-24), cancellationToken);

            var recentAuditsRaw = await _auditTrailRepository.GetRecentAsync(10, cancellationToken);
            var recentErrorsRaw = await _systemErrorReportRepository.GetRecentAsync(10, cancellationToken);
            var failedPrintJobsRaw = await _ticketPrintJobRepository.GetRecentFailuresAsync(10, cancellationToken);
            var failedPdfJobsRaw = await _pdfGenerationJobRepository.GetRecentFailuresAsync(10, cancellationToken);

            var fallbackStatus = await _healthProbe.GetFallbackLogStatusAsync(cancellationToken);
            var healthChecks = new List<OperationalHealthCheckDto>
            {
                await _healthProbe.CheckDatabaseAsync(cancellationToken),
                await _healthProbe.CheckErpQueueConsistencyAsync(cancellationToken),
                await _healthProbe.CheckWorkerHealthAsync(cancellationToken),
                BuildIndicatorHealthCheck(),
                await _healthProbe.CheckPrinterAccessAsync(cancellationToken),
                await _healthProbe.CheckPdfStoragePathAsync(cancellationToken),
                BuildSeedDataHealthCheck(indicatorConfigured, license is not null, enabledFeatures),
                BuildLicenseHealthCheck(license, utcNow),
                BuildFallbackLogHealthCheck(fallbackStatus)
            };

            var alerts = BuildAlerts(
                license,
                indicatorConfigured,
                activeCameras,
                totalUsers,
                failedTicketPrintJobs,
                failedPdfGenerationJobs,
                unresolvedSystemErrors,
                recentHardwareFaults,
                fallbackStatus);

            var issues = BuildIssues(
                unresolvedSystemErrors,
                criticalSystemErrors,
                latestSystemError?.OccurredAtUtc,
                failedTicketPrintJobs,
                latestFailedPrintJob?.UpdatedAtUtc,
                failedPdfGenerationJobs,
                latestFailedPdfJob?.UpdatedAtUtc,
                recentHardwareFaults,
                fallbackStatus);

            var dto = new SuperAdminDashboardDto
            {
                LicenseExists = license is not null,
                LicenseExpiryDateUtc = license?.ExpiryDateUtc,
                IsLicenseActive = license?.IsActive ?? false,
                IsLicenseExpired = license?.IsExpired(utcNow) ?? true,

                TotalUsers = totalUsers,
                TotalSuppliers = totalSuppliers,
                TotalMaterials = totalMaterials,
                ActiveCameras = activeCameras,
                EnabledFeatures = enabledFeatures,
                IndicatorConfigured = indicatorConfigured,

                OpenBugReports = openBugReports,
                UnresolvedSystemErrors = unresolvedSystemErrors,
                FailedTicketPrintJobs = failedTicketPrintJobs,
                FailedPdfGenerationJobs = failedPdfGenerationJobs,
                PendingTicketPrintJobs = pendingTicketPrintJobs,
                PendingPdfGenerationJobs = pendingPdfGenerationJobs,
                RecentHardwareFaults = recentHardwareFaults,
                FallbackLoggingActive = fallbackStatus.IsActive,
                IndicatorHealth = _indicatorAgent.CurrentState.HealthStatus.ToString(),
                IndicatorMessage = _indicatorAgent.CurrentState.StatusMessage,

                Alerts = alerts,
                HealthChecks = healthChecks,
                Issues = issues,
                FailedOutputJobs = MapFailedOutputJobs(failedPrintJobsRaw, failedPdfJobsRaw),
                RecentAudits = recentAuditsRaw.Select(MapAudit).ToList(),
                RecentSystemErrors = recentErrorsRaw.Select(MapSystemError).ToList()
            };

            return Result<SuperAdminDashboardDto>.Success(dto);
        }
        catch (Exception ex)
        {
            await _exceptionLogger.LogAsync(
                ex,
                "Super Admin dashboard aggregate load failed",
                nameof(GetAsync),
                new ExceptionLogContext { MethodName = nameof(GetAsync) },
                cancellationToken);

            return Result<SuperAdminDashboardDto>.Failure("Super Admin dashboard could not be loaded. The error was logged.");
        }
    }

    private OperationalHealthCheckDto BuildIndicatorHealthCheck()
    {
        var state = _indicatorAgent.CurrentState;
        var status = state.HealthStatus switch
        {
            IndicatorHealthStatus.Online => OperationalHealthStatus.Healthy,
            IndicatorHealthStatus.Connecting or IndicatorHealthStatus.Reconnecting or IndicatorHealthStatus.Degraded or IndicatorHealthStatus.Stale => OperationalHealthStatus.Warning,
            IndicatorHealthStatus.Offline or IndicatorHealthStatus.Faulted => OperationalHealthStatus.Critical,
            _ => OperationalHealthStatus.Unknown
        };

        return new OperationalHealthCheckDto
        {
            Name = "Indicator Agent",
            Status = status,
            Message = $"{state.HealthStatus}: {state.StatusMessage}",
            CheckedAtUtc = DateTime.UtcNow
        };
    }

    private static OperationalHealthCheckDto BuildSeedDataHealthCheck(bool indicatorConfigured, bool licenseExists, int enabledFeatures)
    {
        var missing = new List<string>();
        if (!indicatorConfigured)
            missing.Add("indicator settings");
        if (!licenseExists)
            missing.Add("license");

        return new OperationalHealthCheckDto
        {
            Name = "Required Seed Data",
            Status = missing.Count == 0 ? OperationalHealthStatus.Healthy : OperationalHealthStatus.Warning,
            Message = missing.Count == 0
                ? $"Required settings are present. Enabled features: {enabledFeatures}."
                : "Missing " + string.Join(", ", missing) + ".",
            CheckedAtUtc = DateTime.UtcNow
        };
    }

    private static OperationalHealthCheckDto BuildLicenseHealthCheck(Domain.Entities.SystemLicense? license, DateTime utcNow)
    {
        if (license is null)
        {
            return new OperationalHealthCheckDto
            {
                Name = "License",
                Status = OperationalHealthStatus.Critical,
                Message = "License is not initialized.",
                CheckedAtUtc = utcNow
            };
        }

        var status = license.IsExpired(utcNow)
            ? OperationalHealthStatus.Critical
            : license.ExpiryDateUtc.Date <= utcNow.Date.AddDays(7)
                ? OperationalHealthStatus.Warning
                : OperationalHealthStatus.Healthy;

        return new OperationalHealthCheckDto
        {
            Name = "License",
            Status = status,
            Message = $"Expires {license.ExpiryDateUtc:yyyy-MM-dd}.",
            CheckedAtUtc = utcNow
        };
    }

    private static OperationalHealthCheckDto BuildFallbackLogHealthCheck(FallbackLogStatusDto fallbackStatus)
    {
        return new OperationalHealthCheckDto
        {
            Name = "Fallback Logs",
            Status = fallbackStatus.IsActive ? OperationalHealthStatus.Warning : OperationalHealthStatus.Healthy,
            Message = fallbackStatus.IsActive
                ? $"{fallbackStatus.FileCount} fallback log file(s) found. Latest: {fallbackStatus.LatestWriteUtc:O}."
                : "No fallback log files detected.",
            CheckedAtUtc = DateTime.UtcNow
        };
    }

    private static IReadOnlyCollection<string> BuildAlerts(
        Domain.Entities.SystemLicense? license,
        bool indicatorConfigured,
        int activeCameras,
        int totalUsers,
        int failedTicketPrintJobs,
        int failedPdfGenerationJobs,
        int unresolvedSystemErrors,
        int recentHardwareFaults,
        FallbackLogStatusDto fallbackStatus)
    {
        var alerts = new List<string>();
        var utcNow = DateTime.UtcNow;

        if (license is null)
            alerts.Add("License is not initialized.");
        else if (license.IsExpired(utcNow))
            alerts.Add("License is expired.");
        else if (license.ExpiryDateUtc.Date <= utcNow.Date.AddDays(7))
            alerts.Add("License will expire within 7 days.");

        if (!indicatorConfigured)
            alerts.Add("Indicator settings are not configured.");
        if (activeCameras == 0)
            alerts.Add("No active cameras configured.");
        if (totalUsers == 0)
            alerts.Add("No users found in the system.");
        if (unresolvedSystemErrors > 0)
            alerts.Add($"{unresolvedSystemErrors} unresolved system error(s) need review.");
        if (failedTicketPrintJobs > 0)
            alerts.Add($"{failedTicketPrintJobs} ticket print job(s) failed and can be retried.");
        if (failedPdfGenerationJobs > 0)
            alerts.Add($"{failedPdfGenerationJobs} PDF generation job(s) failed and can be retried.");
        if (recentHardwareFaults > 0)
            alerts.Add($"{recentHardwareFaults} hardware fault(s) recorded in the last 24 hours.");
        if (fallbackStatus.IsActive)
            alerts.Add("Fallback logging is active. Import/view fallback logs after DB logging recovers.");

        return alerts;
    }

    private static IReadOnlyCollection<OperationalIssueDto> BuildIssues(
        int unresolvedSystemErrors,
        int criticalSystemErrors,
        DateTime? latestSystemErrorUtc,
        int failedTicketPrintJobs,
        DateTime? latestPrintFailureUtc,
        int failedPdfGenerationJobs,
        DateTime? latestPdfFailureUtc,
        int recentHardwareFaults,
        FallbackLogStatusDto fallbackStatus)
    {
        var issues = new List<OperationalIssueDto>();

        if (unresolvedSystemErrors > 0)
        {
            issues.Add(new OperationalIssueDto
            {
                Category = "Exceptions",
                Severity = criticalSystemErrors > 0 ? ErrorSeverity.Critical : ErrorSeverity.Error,
                Title = "Unresolved system exceptions",
                Detail = $"{criticalSystemErrors} critical, {unresolvedSystemErrors} total unresolved.",
                Count = unresolvedSystemErrors,
                LastSeenUtc = latestSystemErrorUtc,
                RecoveryAction = "Review error reports"
            });
        }

        if (recentHardwareFaults > 0)
        {
            issues.Add(new OperationalIssueDto
            {
                Category = "Hardware",
                Severity = ErrorSeverity.Warning,
                Title = "Recent indicator/hardware faults",
                Detail = "Hardware logs show faults in the last 24 hours.",
                Count = recentHardwareFaults,
                LastSeenUtc = DateTime.UtcNow,
                RecoveryAction = "Reconnect or reload indicator"
            });
        }

        if (failedTicketPrintJobs > 0)
        {
            issues.Add(new OperationalIssueDto
            {
                Category = "Print",
                Severity = ErrorSeverity.Error,
                Title = "Failed ticket print jobs",
                Detail = "Retry after verifying printer access.",
                Count = failedTicketPrintJobs,
                LastSeenUtc = latestPrintFailureUtc,
                RecoveryAction = "Retry print job"
            });
        }

        if (failedPdfGenerationJobs > 0)
        {
            issues.Add(new OperationalIssueDto
            {
                Category = "PDF",
                Severity = ErrorSeverity.Error,
                Title = "Failed PDF generation jobs",
                Detail = "Retry after verifying storage health.",
                Count = failedPdfGenerationJobs,
                LastSeenUtc = latestPdfFailureUtc,
                RecoveryAction = "Retry PDF job"
            });
        }

        if (fallbackStatus.IsActive)
        {
            issues.Add(new OperationalIssueDto
            {
                Category = "Logging",
                Severity = ErrorSeverity.Warning,
                Title = "Fallback logging active",
                Detail = $"{fallbackStatus.FileCount} fallback log file(s) in {fallbackStatus.DirectoryPath}.",
                Count = fallbackStatus.FileCount,
                LastSeenUtc = fallbackStatus.LatestWriteUtc,
                RecoveryAction = "Import fallback logs"
            });
        }

        return issues;
    }

    private static IReadOnlyCollection<OutputJobDto> MapFailedOutputJobs(
        IReadOnlyCollection<Domain.Entities.TicketPrintJob> printJobs,
        IReadOnlyCollection<Domain.Entities.PdfGenerationJob> pdfJobs)
    {
        return printJobs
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
            .Take(10)
            .ToList();
    }

    private static AuditTrailDto MapAudit(Domain.Entities.AuditTrail item)
    {
        return new AuditTrailDto
        {
            Id = item.Id,
            UserId = item.UserId,
            ActionType = item.ActionType,
            Description = item.Description,
            OldValue = item.OldValue,
            NewValue = item.NewValue,
            CreatedAtUtc = item.CreatedAtUtc
        };
    }

    private static SystemErrorReportDto MapSystemError(Domain.Entities.SystemErrorReport item)
    {
        return new SystemErrorReportDto
        {
            Id = item.Id,
            Title = item.Title,
            Message = item.Message,
            StackTrace = item.StackTrace,
            Source = item.Source,
            Severity = item.Severity,
            IsResolved = item.IsResolved,
            OccurredAtUtc = item.OccurredAtUtc
        };
    }
}
