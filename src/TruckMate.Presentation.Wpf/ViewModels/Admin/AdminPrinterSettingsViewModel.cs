using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminPrinterSettingsViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly SystemSettingsManagementService _settingsService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private string? _selectedPrinterName;
    private bool _hasDetectedPrinters;
    private bool _isBusy;
    private bool _isInitialized;

    public AdminPrinterSettingsViewModel(
        SystemSettingsManagementService settingsService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        SavePrinterCommand = new AsyncRelayCommand(SavePrinterAsync, () => !IsBusy);
    }

    public ObservableCollection<string> InstalledPrinters { get; } = new();

    public string? SelectedPrinterName
    {
        get => _selectedPrinterName;
        set => SetProperty(ref _selectedPrinterName, value);
    }

    public bool HasInstalledPrinters
    {
        get => _hasDetectedPrinters;
        private set => SetProperty(ref _hasDetectedPrinters, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                SavePrinterCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SavePrinterCommand { get; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => LoadCoreAsync(skipIfInitialized: true);

    public Task LoadAsync() => LoadCoreAsync(skipIfInitialized: false);

    private async Task LoadCoreAsync(bool skipIfInitialized)
    {
        await _loadLock.WaitAsync();
        try
        {
            if (skipIfInitialized && _isInitialized)
                return;

            IsBusy = true;

            InstalledPrinters.Clear();

            var printers = await _settingsService.GetInstalledPrintersAsync();
            foreach (var printer in printers)
            {
                InstalledPrinters.Add(printer);
            }

            HasInstalledPrinters = printers.Count > 0;

            var printerSetting = await _settingsService.GetPrinterSettingAsync();
            if (printerSetting.IsSuccess && printerSetting.Value is not null)
            {
                var savedPrinter = printerSetting.Value.PrinterName;

                if (!string.IsNullOrWhiteSpace(savedPrinter) &&
                    !InstalledPrinters.Contains(savedPrinter, StringComparer.OrdinalIgnoreCase))
                {
                    InstalledPrinters.Insert(0, savedPrinter);
                }

                SelectedPrinterName = savedPrinter;
            }
            else
            {
                SelectedPrinterName = InstalledPrinters.FirstOrDefault();
            }

            _isInitialized = true;
        }
        catch (Exception ex)
        {
            await LogPrinterExceptionAsync(ex, "Admin printer settings load failed", nameof(LoadCoreAsync));
            _dialogService.ShowError("Failed to load printer settings. The error was logged.");
        }
        finally
        {
            IsBusy = false;
            _loadLock.Release();
        }
    }

    private async Task SavePrinterAsync()
    {
        try
        {
            IsBusy = true;

            if (!HasInstalledPrinters)
            {
                _dialogService.ShowError("No installed printers were found on this machine.");
                return;
            }

            if (string.IsNullOrWhiteSpace(SelectedPrinterName))
            {
                _dialogService.ShowError("Please select a printer.");
                return;
            }

            var result = await _settingsService.SavePrinterSettingAsync(SelectedPrinterName);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to save printer setting.");
                return;
            }

            _dialogService.ShowInfo("Printer setting saved successfully.");
            _isInitialized = false;
            await LoadCoreAsync(skipIfInitialized: false);
        }
        catch (Exception ex)
        {
            await LogPrinterExceptionAsync(ex, "Admin printer setting save failed", nameof(SavePrinterAsync));
            _dialogService.ShowError("Failed to save printer setting. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task LogPrinterExceptionAsync(Exception exception, string title, string methodName)
    {
        return LogSafelyAsync(
            _exceptionLogger,
            exception,
            title,
            methodName,
            new ExceptionLogContext { MethodName = methodName }.Add("SelectedPrinterName", SelectedPrinterName));
    }
}
