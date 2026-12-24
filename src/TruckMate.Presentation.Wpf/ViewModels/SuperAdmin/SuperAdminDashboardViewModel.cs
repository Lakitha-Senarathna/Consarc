using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Audit;
using TruckMate.Application.DTOs.SuperAdmin;
using TruckMate.Application.DTOs.System;
using TruckMate.Application.Features.SuperAdmin.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminDashboardViewModel : ViewModelBase
{
    private readonly SuperAdminDashboardService _dashboardService;
    private readonly OutputJobRecoveryService _recoveryService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private string _licenseStatus = "Unknown";
    private string _licenseExpiry = "-";
    private string _indicatorHealth = "Unknown";
    private string _indicatorMessage = string.Empty;
    private int _totalUsers;
    private int _totalSuppliers;
    private int _totalMaterials;
    private int _activeCameras;
    private int _enabledFeatures;
    private int _openBugReports;
    private int _unresolvedSystemErrors;
    private int _failedTicketPrintJobs;
    private int _failedPdfGenerationJobs;
    private int _pendingTicketPrintJobs;
    private int _pendingPdfGenerationJobs;
    private int _recentHardwareFaults;
    private bool _fallbackLoggingActive;
    private bool _indicatorConfigured;
    private bool _isBusy;
    private OutputJobDto? _selectedFailedJob;

    public string LicenseStatus
    {
        get => _licenseStatus;
        set => SetProperty(ref _licenseStatus, value);
    }

    public string LicenseExpiry
    {
        get => _licenseExpiry;
        set => SetProperty(ref _licenseExpiry, value);
    }

    public string IndicatorHealth
    {
        get => _indicatorHealth;
        set => SetProperty(ref _indicatorHealth, value);
    }

    public string IndicatorMessage
    {
        get => _indicatorMessage;
        set => SetProperty(ref _indicatorMessage, value);
    }

    public int TotalUsers
    {
        get => _totalUsers;
        set => SetProperty(ref _totalUsers, value);
    }

    public int TotalSuppliers
    {
        get => _totalSuppliers;
        set => SetProperty(ref _totalSuppliers, value);
    }

    public int TotalMaterials
    {
        get => _totalMaterials;
        set => SetProperty(ref _totalMaterials, value);
    }

    public int ActiveCameras
    {
        get => _activeCameras;
        set => SetProperty(ref _activeCameras, value);
    }

    public int EnabledFeatures
    {
        get => _enabledFeatures;
        set => SetProperty(ref _enabledFeatures, value);
    }

    public int OpenBugReports
    {
        get => _openBugReports;
        set => SetProperty(ref _openBugReports, value);
    }

    public int UnresolvedSystemErrors
    {
        get => _unresolvedSystemErrors;
        set => SetProperty(ref _unresolvedSystemErrors, value);
    }

    public int FailedTicketPrintJobs
    {
        get => _failedTicketPrintJobs;
        set => SetProperty(ref _failedTicketPrintJobs, value);
    }

    public int FailedPdfGenerationJobs
    {
        get => _failedPdfGenerationJobs;
        set => SetProperty(ref _failedPdfGenerationJobs, value);
    }

    public int PendingTicketPrintJobs
    {
        get => _pendingTicketPrintJobs;
        set => SetProperty(ref _pendingTicketPrintJobs, value);
    }

    public int PendingPdfGenerationJobs
    {
        get => _pendingPdfGenerationJobs;
        set => SetProperty(ref _pendingPdfGenerationJobs, value);
    }

    public int RecentHardwareFaults
    {
        get => _recentHardwareFaults;
        set => SetProperty(ref _recentHardwareFaults, value);
    }

    public bool FallbackLoggingActive
    {
        get => _fallbackLoggingActive;
        set => SetProperty(ref _fallbackLoggingActive, value);
    }

    public bool IndicatorConfigured
    {
        get => _indicatorConfigured;
        set => SetProperty(ref _indicatorConfigured, value);
    }

    public OutputJobDto? SelectedFailedJob
    {
        get => _selectedFailedJob;
        set
        {
            if (SetProperty(ref _selectedFailedJob, value))
            {
                RetrySelectedPrintJobCommand.RaiseCanExecuteChanged();
                RetrySelectedPdfJobCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ObservableCollection<string> Alerts { get; } = new();
    public ObservableCollection<OperationalHealthCheckDto> HealthChecks { get; } = new();
    public ObservableCollection<OperationalIssueDto> Issues { get; } = new();
    public ObservableCollection<OutputJobDto> FailedOutputJobs { get; } = new();
    public ObservableCollection<AuditTrailDto> RecentAudits { get; } = new();
    public ObservableCollection<SystemErrorReportDto> RecentSystemErrors { get; } = new();

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
                RaiseCommandStates();
        }
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand ReconnectIndicatorCommand { get; }
    public AsyncRelayCommand ReloadIndicatorSettingsCommand { get; }
    public AsyncRelayCommand RetrySelectedPrintJobCommand { get; }
    public AsyncRelayCommand RetrySelectedPdfJobCommand { get; }
    public AsyncRelayCommand TestPrinterCommand { get; }
    public AsyncRelayCommand ImportFallbackLogsCommand { get; }

    public SuperAdminDashboardViewModel(
        SuperAdminDashboardService dashboardService,
        OutputJobRecoveryService recoveryService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _dashboardService = dashboardService;
        _recoveryService = recoveryService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        ReconnectIndicatorCommand = new AsyncRelayCommand(ct => ExecuteRecoveryAsync(() => _recoveryService.ReconnectIndicatorAsync(ct), ct), () => !IsBusy);
        ReloadIndicatorSettingsCommand = new AsyncRelayCommand(ct => ExecuteRecoveryAsync(() => _recoveryService.ReloadIndicatorSettingsAsync(ct), ct), () => !IsBusy);
        RetrySelectedPrintJobCommand = new AsyncRelayCommand(ct => RetryPrintAsync(ct), () => !IsBusy && SelectedFailedJob is not null && SelectedFailedJob.JobType.StartsWith("Ticket print", StringComparison.OrdinalIgnoreCase));
        RetrySelectedPdfJobCommand = new AsyncRelayCommand(ct => RetryPdfAsync(ct), () => !IsBusy && SelectedFailedJob is not null && SelectedFailedJob.JobType.StartsWith("PDF", StringComparison.OrdinalIgnoreCase));
        TestPrinterCommand = new AsyncRelayCommand(ct => ExecuteRecoveryAsync(() => _recoveryService.TestPrinterAsync(ct), ct), () => !IsBusy);
        ImportFallbackLogsCommand = new AsyncRelayCommand(ct => ExecuteRecoveryAsync(() => _recoveryService.ImportFallbackLogsAsync(ct), ct), () => !IsBusy);
    }

    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            ClearCollections();

            var result = await _dashboardService.GetAsync();
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Failed to load dashboard.");
                return;
            }

            Apply(result.Value);
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Super Admin dashboard load failed",
                nameof(LoadAsync),
                new ExceptionLogContext { MethodName = nameof(LoadAsync) });
            _dialogService.ShowError("Failed to load Super Admin dashboard. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RetryPrintAsync(CancellationToken cancellationToken)
    {
        if (SelectedFailedJob is null)
            return;

        await ExecuteRecoveryAsync(
            () => _recoveryService.RetryTicketPrintJobAsync(SelectedFailedJob.Id, cancellationToken),
            cancellationToken);
    }

    private async Task RetryPdfAsync(CancellationToken cancellationToken)
    {
        if (SelectedFailedJob is null)
            return;

        await ExecuteRecoveryAsync(
            () => _recoveryService.RetryPdfGenerationJobAsync(SelectedFailedJob.Id, cancellationToken),
            cancellationToken);
    }

    private async Task ExecuteRecoveryAsync(Func<Task<Application.Common.Result>> action, CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;
            var result = await action();

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Recovery action failed.");
                return;
            }

            if (result.Warnings.Count > 0)
                _dialogService.ShowWarning(string.Join(Environment.NewLine, result.Warnings));
            else
                _dialogService.ShowInfo("Recovery action completed.");

            await LoadAsync();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Super Admin dashboard recovery action failed",
                nameof(ExecuteRecoveryAsync),
                new ExceptionLogContext { MethodName = nameof(ExecuteRecoveryAsync) });
            _dialogService.ShowError("Recovery action failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(SuperAdminDashboardDto dto)
    {
        LicenseStatus = dto.LicenseExists
            ? dto.IsLicenseExpired ? "Expired" : dto.IsLicenseActive ? "Active" : "Inactive"
            : "Not Initialized";

        LicenseExpiry = dto.LicenseExpiryDateUtc?.ToLocalTime().ToString("yyyy-MM-dd") ?? "-";
        IndicatorHealth = dto.IndicatorHealth;
        IndicatorMessage = dto.IndicatorMessage;

        TotalUsers = dto.TotalUsers;
        TotalSuppliers = dto.TotalSuppliers;
        TotalMaterials = dto.TotalMaterials;
        ActiveCameras = dto.ActiveCameras;
        EnabledFeatures = dto.EnabledFeatures;
        OpenBugReports = dto.OpenBugReports;
        UnresolvedSystemErrors = dto.UnresolvedSystemErrors;
        FailedTicketPrintJobs = dto.FailedTicketPrintJobs;
        FailedPdfGenerationJobs = dto.FailedPdfGenerationJobs;
        PendingTicketPrintJobs = dto.PendingTicketPrintJobs;
        PendingPdfGenerationJobs = dto.PendingPdfGenerationJobs;
        RecentHardwareFaults = dto.RecentHardwareFaults;
        FallbackLoggingActive = dto.FallbackLoggingActive;
        IndicatorConfigured = dto.IndicatorConfigured;

        foreach (var alert in dto.Alerts)
            Alerts.Add(alert);
        foreach (var item in dto.HealthChecks)
            HealthChecks.Add(item);
        foreach (var item in dto.Issues)
            Issues.Add(item);
        foreach (var item in dto.FailedOutputJobs)
            FailedOutputJobs.Add(item);
        foreach (var item in dto.RecentAudits)
            RecentAudits.Add(item);
        foreach (var item in dto.RecentSystemErrors)
            RecentSystemErrors.Add(item);
    }

    private void ClearCollections()
    {
        Alerts.Clear();
        HealthChecks.Clear();
        Issues.Clear();
        FailedOutputJobs.Clear();
        RecentAudits.Clear();
        RecentSystemErrors.Clear();
        SelectedFailedJob = null;
    }

    private void RaiseCommandStates()
    {
        RefreshCommand.RaiseCanExecuteChanged();
        ReconnectIndicatorCommand.RaiseCanExecuteChanged();
        ReloadIndicatorSettingsCommand.RaiseCanExecuteChanged();
        RetrySelectedPrintJobCommand.RaiseCanExecuteChanged();
        RetrySelectedPdfJobCommand.RaiseCanExecuteChanged();
        TestPrinterCommand.RaiseCanExecuteChanged();
        ImportFallbackLogsCommand.RaiseCanExecuteChanged();
    }
}
