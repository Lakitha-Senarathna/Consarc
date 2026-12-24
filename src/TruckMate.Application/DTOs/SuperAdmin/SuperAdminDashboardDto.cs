using TruckMate.Application.DTOs.Audit;
using TruckMate.Application.DTOs.System;

namespace TruckMate.Application.DTOs.SuperAdmin;

public sealed class SuperAdminDashboardDto
{
    public bool LicenseExists { get; init; }
    public DateTime? LicenseExpiryDateUtc { get; init; }
    public bool IsLicenseActive { get; init; }
    public bool IsLicenseExpired { get; init; }

    public int TotalUsers { get; init; }
    public int TotalSuppliers { get; init; }
    public int TotalMaterials { get; init; }
    public int ActiveCameras { get; init; }
    public int EnabledFeatures { get; init; }
    public bool IndicatorConfigured { get; init; }

    public int OpenBugReports { get; init; }
    public int UnresolvedSystemErrors { get; init; }
    public int FailedTicketPrintJobs { get; init; }
    public int FailedPdfGenerationJobs { get; init; }
    public int PendingTicketPrintJobs { get; init; }
    public int PendingPdfGenerationJobs { get; init; }
    public int RecentHardwareFaults { get; init; }
    public bool FallbackLoggingActive { get; init; }
    public string IndicatorHealth { get; init; } = "Unknown";
    public string IndicatorMessage { get; init; } = string.Empty;

    public IReadOnlyCollection<string> Alerts { get; init; } = Array.Empty<string>();
    public IReadOnlyCollection<OperationalHealthCheckDto> HealthChecks { get; init; } = Array.Empty<OperationalHealthCheckDto>();
    public IReadOnlyCollection<OperationalIssueDto> Issues { get; init; } = Array.Empty<OperationalIssueDto>();
    public IReadOnlyCollection<OutputJobDto> FailedOutputJobs { get; init; } = Array.Empty<OutputJobDto>();
    public IReadOnlyCollection<AuditTrailDto> RecentAudits { get; init; } = Array.Empty<AuditTrailDto>();
    public IReadOnlyCollection<SystemErrorReportDto> RecentSystemErrors { get; init; } = Array.Empty<SystemErrorReportDto>();
}
