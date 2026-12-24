using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.SuperAdmin.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminLicenseViewModel : ViewModelBase
{
    private readonly LicenseService _licenseService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _operationLock = new(1, 1);

    private DateTime _installedDate = DateTime.Today;
    private int _durationMonths = 3;
    private string _machineUuid = string.Empty;
    private DateTime? _expiryDate = DateTime.Today.AddMonths(3);
    private bool _isActive;
    private bool _isExpired;
    private bool _isBusy;
    private string _statusText = "Unknown";

    public DateTime InstalledDate
    {
        get => _installedDate;
        set
        {
            if (SetProperty(ref _installedDate, value))
                ExpiryDate = _installedDate.Date.AddMonths(DurationMonths);
        }
    }

    public int DurationMonths
    {
        get => _durationMonths;
        set
        {
            if (SetProperty(ref _durationMonths, value))
                ExpiryDate = InstalledDate.Date.AddMonths(_durationMonths);
        }
    }

    public string MachineUuid
    {
        get => _machineUuid;
        set => SetProperty(ref _machineUuid, value);
    }

    public DateTime? ExpiryDate
    {
        get => _expiryDate;
        set => SetProperty(ref _expiryDate, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool IsExpired
    {
        get => _isExpired;
        set => SetProperty(ref _isExpired, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                InitializeCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand InitializeCommand { get; }

    public SuperAdminLicenseViewModel(
        LicenseService licenseService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _licenseService = licenseService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        InitializeCommand = new AsyncRelayCommand(InitializeAsync, () => !IsBusy);
    }

    public async Task LoadAsync()
    {
        if (!await _operationLock.WaitAsync(0))
            return;

        try
        {
            IsBusy = true;

            await LoadCoreAsync();
        }
        catch (Exception ex)
        {
            await LogLicenseExceptionAsync(ex, "Super Admin license load failed", nameof(LoadAsync));
            _dialogService.ShowError("Failed to load license. The error was logged.");
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    private async Task InitializeAsync()
    {
        if (!await _operationLock.WaitAsync(0))
            return;

        try
        {
            IsBusy = true;

            var installDate = InstalledDate.Year <= 1 ? DateTime.Today : InstalledDate.Date;
            var duration = DurationMonths <= 0 ? 3 : DurationMonths;

            var result = await _licenseService.InitializeAsync(
                installDate.ToUniversalTime(),
                duration);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to activate license.");
                return;
            }

            _dialogService.ShowInfo("License activated successfully.");
            await LoadCoreAsync();
        }
        catch (Exception ex)
        {
            await LogLicenseExceptionAsync(ex, "Super Admin license initialization failed", nameof(InitializeAsync));
            _dialogService.ShowError("Failed to initialize license. The error was logged.");
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    private async Task LoadCoreAsync()
    {
        MachineUuid = await _licenseService.GetCurrentMachineUuidAsync();

        var result = await _licenseService.GetAsync();
        if (!result.IsSuccess || result.Value is null)
        {
            InstalledDate = DateTime.Today;
            DurationMonths = 3;
            ExpiryDate = InstalledDate.AddMonths(DurationMonths);

            IsActive = false;
            IsExpired = true;
            StatusText = "License not initialized";
            return;
        }

        var license = result.Value;

        InstalledDate = license.InstalledDateUtc.Year <= 1
            ? DateTime.Today
            : license.InstalledDateUtc.ToLocalTime().Date;

        DurationMonths = license.DurationMonths <= 0
            ? 3
            : license.DurationMonths;

        ExpiryDate = InstalledDate.AddMonths(DurationMonths);

        IsActive = license.IsActive;
        IsExpired = license.IsExpired(DateTime.UtcNow);
        StatusText = IsExpired ? "Expired" : "Active";
    }

    private Task LogLicenseExceptionAsync(Exception exception, string title, string methodName)
    {
        return LogSafelyAsync(
            _exceptionLogger,
            exception,
            title,
            methodName,
            new ExceptionLogContext { MethodName = methodName }
                .Add("MachineUuid", MachineUuid)
                .Add("InstalledDate", InstalledDate)
                .Add("DurationMonths", DurationMonths));
    }
}
