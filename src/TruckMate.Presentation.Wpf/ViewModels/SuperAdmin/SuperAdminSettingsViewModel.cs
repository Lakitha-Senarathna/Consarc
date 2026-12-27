using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminSettingsViewModel : ViewModelBase
{
    private readonly SystemSettingsManagementService _settingsService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    /// <summary>ANPR camera section (own view model, own live status updates).</summary>
    public AnprCameraSettingsViewModel AnprSettings { get; }

    /// <summary>ESP32 traffic light section (own view model, own live status updates).</summary>
    public TrafficLightSettingsViewModel TrafficLightSettings { get; }

    public ObservableCollection<ServiceToggleDto> FeatureToggles { get; } = new();
    public ObservableCollection<CameraSettingDto> Cameras { get; } = new();

    private CameraSettingDto? _selectedCamera;

    private bool _indicatorEnabled;
    private IndicatorType _selectedIndicatorType;
    private IndicatorCommunicationMode _selectedCommunicationMode;
    private IndicatorProtocolProfile _selectedProtocolProfile;

    private string? _ipAddress;
    private int? _tcpPort;

    private string? _serialPortName;
    private int? _baudRate;
    private string? _parity;
    private int? _dataBits;
    private string? _stopBits;

    private int _stableHoldMilliseconds = 2000;
    private int _readTimeoutMilliseconds = 500;
    private int _maxReadingAgeMilliseconds = 3000;
    private int _reconnectDelayMilliseconds = 3000;
    private bool _enableRawLogging;

    private string _cameraName = string.Empty;
    private string _cameraUrl = string.Empty;
    private bool _cameraActive = true;
    private bool _cameraCaptureOnSave = true;
    private int _cameraOrder = 1;

    private bool _isBusy;

    public Array IndicatorTypes => Enum.GetValues(typeof(IndicatorType));
    public Array CommunicationModes => Enum.GetValues(typeof(IndicatorCommunicationMode));
    public Array ProtocolProfiles => Enum.GetValues(typeof(IndicatorProtocolProfile));

    public ObservableCollection<string> InstalledPrinters { get; } = new();

    private string? _selectedPrinterName;
    public string? SelectedPrinterName
    {
        get => _selectedPrinterName;
        set => SetProperty(ref _selectedPrinterName, value);
    }

    private decimal _minAllowedWeight;
    public decimal MinAllowedWeight
    {
        get => _minAllowedWeight;
        set => SetProperty(ref _minAllowedWeight, value);
    }

    private decimal _maxAllowedWeight = 60000;
    public decimal MaxAllowedWeight
    {
        get => _maxAllowedWeight;
        set => SetProperty(ref _maxAllowedWeight, value);
    }

    public CameraSettingDto? SelectedCamera
    {
        get => _selectedCamera;
        set
        {
            if (SetProperty(ref _selectedCamera, value) && value is not null)
            {
                CameraName = value.CameraName;
                CameraUrl = value.StreamUrl;
                CameraActive = value.IsActive;
                CameraCaptureOnSave = value.CaptureOnSave;
                CameraOrder = value.CameraOrder;
            }
        }
    }

    public bool IndicatorEnabled
    {
        get => _indicatorEnabled;
        set => SetProperty(ref _indicatorEnabled, value);
    }

    public IndicatorType SelectedIndicatorType
    {
        get => _selectedIndicatorType;
        set
        {
            if (SetProperty(ref _selectedIndicatorType, value))
            {
                OnPropertyChanged(nameof(IsProtocolProfileVisible));
            }
        }
    }

    public IndicatorCommunicationMode SelectedCommunicationMode
    {
        get => _selectedCommunicationMode;
        set
        {
            if (SetProperty(ref _selectedCommunicationMode, value))
            {
                OnPropertyChanged(nameof(IsSerialVisible));
                OnPropertyChanged(nameof(IsNetworkVisible));
            }
        }
    }

    public IndicatorProtocolProfile SelectedProtocolProfile
    {
        get => _selectedProtocolProfile;
        set => SetProperty(ref _selectedProtocolProfile, value);
    }

    public string? IpAddress
    {
        get => _ipAddress;
        set => SetProperty(ref _ipAddress, value);
    }

    public int? TcpPort
    {
        get => _tcpPort;
        set => SetProperty(ref _tcpPort, value);
    }

    public string? SerialPortName
    {
        get => _serialPortName;
        set => SetProperty(ref _serialPortName, value);
    }

    public int? BaudRate
    {
        get => _baudRate;
        set => SetProperty(ref _baudRate, value);
    }

    public string? Parity
    {
        get => _parity;
        set => SetProperty(ref _parity, value);
    }

    public int? DataBits
    {
        get => _dataBits;
        set => SetProperty(ref _dataBits, value);
    }

    public string? StopBits
    {
        get => _stopBits;
        set => SetProperty(ref _stopBits, value);
    }

    public int StableHoldMilliseconds
    {
        get => _stableHoldMilliseconds;
        set => SetProperty(ref _stableHoldMilliseconds, value);
    }

    public int ReadTimeoutMilliseconds
    {
        get => _readTimeoutMilliseconds;
        set => SetProperty(ref _readTimeoutMilliseconds, value);
    }

    public int MaxReadingAgeMilliseconds
    {
        get => _maxReadingAgeMilliseconds;
        set => SetProperty(ref _maxReadingAgeMilliseconds, value);
    }

    public int ReconnectDelayMilliseconds
    {
        get => _reconnectDelayMilliseconds;
        set => SetProperty(ref _reconnectDelayMilliseconds, value);
    }

    public bool EnableRawLogging
    {
        get => _enableRawLogging;
        set => SetProperty(ref _enableRawLogging, value);
    }

    public bool IsProtocolProfileVisible => SelectedIndicatorType == IndicatorType.In221;
    public bool IsSerialVisible => SelectedCommunicationMode == IndicatorCommunicationMode.Serial;
    public bool IsNetworkVisible => SelectedCommunicationMode == IndicatorCommunicationMode.Network;

    public string CameraName
    {
        get => _cameraName;
        set => SetProperty(ref _cameraName, value);
    }

    public string CameraUrl
    {
        get => _cameraUrl;
        set => SetProperty(ref _cameraUrl, value);
    }

    public bool CameraActive
    {
        get => _cameraActive;
        set => SetProperty(ref _cameraActive, value);
    }

    public bool CameraCaptureOnSave
    {
        get => _cameraCaptureOnSave;
        set => SetProperty(ref _cameraCaptureOnSave, value);
    }

    public int CameraOrder
    {
        get => _cameraOrder;
        set => SetProperty(ref _cameraOrder, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                SaveIndicatorCommand.RaiseCanExecuteChanged();
                SaveCameraCommand.RaiseCanExecuteChanged();
                SaveToggleCommand.RaiseCanExecuteChanged();
                SavePrinterCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SaveIndicatorCommand { get; }
    public AsyncRelayCommand SaveCameraCommand { get; }
    public AsyncRelayCommand SaveToggleCommand { get; }
    public AsyncRelayCommand SavePrinterCommand { get; }

    public SuperAdminSettingsViewModel(
        SystemSettingsManagementService settingsService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger,
        AnprCameraSettingsViewModel anprSettings,
        TrafficLightSettingsViewModel trafficLightSettings)
    {
        _settingsService = settingsService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;
        AnprSettings = anprSettings ?? throw new ArgumentNullException(nameof(anprSettings));
        TrafficLightSettings = trafficLightSettings ?? throw new ArgumentNullException(nameof(trafficLightSettings));

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        SaveIndicatorCommand = new AsyncRelayCommand(SaveIndicatorAsync, () => !IsBusy);
        SaveCameraCommand = new AsyncRelayCommand(SaveCameraAsync, () => !IsBusy);
        SaveToggleCommand = new AsyncRelayCommand(SaveTogglesAsync, () => !IsBusy);
        SavePrinterCommand = new AsyncRelayCommand(SavePrinterAsync, () => !IsBusy);
    }

    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;

            FeatureToggles.Clear();
            Cameras.Clear();

            var toggles = await _settingsService.GetFeatureTogglesAsync();
            if (toggles.IsSuccess && toggles.Value is not null)
            {
                foreach (var item in toggles.Value)
                    FeatureToggles.Add(item);
            }
            else if (!toggles.IsSuccess)
            {
                _dialogService.ShowWarning(toggles.Error ?? "Feature toggles could not be loaded.");
            }

            InstalledPrinters.Clear();
            var printers = await _settingsService.GetInstalledPrintersAsync();
            foreach (var printer in printers)
                InstalledPrinters.Add(printer);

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
                SelectedPrinterName = null;
                _dialogService.ShowWarning(printerSetting.Error ?? "Printer settings are missing.");
            }

            var indicator = await _settingsService.GetIndicatorAsync();
            if (indicator.IsSuccess && indicator.Value is not null)
            {
                IndicatorEnabled = indicator.Value.IsEnabled;
                SelectedIndicatorType = indicator.Value.IndicatorType;
                SelectedCommunicationMode = indicator.Value.CommunicationMode;
                SelectedProtocolProfile = indicator.Value.ProtocolProfile;

                IpAddress = indicator.Value.IpAddress;
                TcpPort = indicator.Value.Port;

                SerialPortName = indicator.Value.SerialPortName;
                BaudRate = indicator.Value.BaudRate;
                Parity = indicator.Value.Parity;
                DataBits = indicator.Value.DataBits;
                StopBits = indicator.Value.StopBits;

                StableHoldMilliseconds = indicator.Value.StableHoldMilliseconds;
                ReadTimeoutMilliseconds = indicator.Value.ReadTimeoutMilliseconds;
                MaxReadingAgeMilliseconds = indicator.Value.MaxReadingAgeMilliseconds;
                ReconnectDelayMilliseconds = indicator.Value.ReconnectDelayMilliseconds;
                EnableRawLogging = indicator.Value.EnableRawLogging;

                MinAllowedWeight = indicator.Value.MinAllowedWeight;
                MaxAllowedWeight = indicator.Value.MaxAllowedWeight;
            }
            else if (!indicator.IsSuccess)
            {
                _dialogService.ShowWarning(indicator.Error ?? "Indicator settings are missing.");
            }

            var cameras = await _settingsService.GetCamerasAsync();
            if (cameras.IsSuccess && cameras.Value is not null)
            {
                foreach (var item in cameras.Value)
                    Cameras.Add(item);
            }
        }
        catch (Exception ex)
        {
            await LogSettingsExceptionAsync(ex, "Super Admin settings load failed", nameof(LoadAsync));
            _dialogService.ShowError("Failed to load settings. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveTogglesAsync()
    {
        try
        {
            IsBusy = true;

            var result = await _settingsService.SaveFeatureTogglesAsync(FeatureToggles.ToList());
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to save feature toggles.");
                return;
            }

            _dialogService.ShowInfo("Feature toggles saved successfully.");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            await LogSettingsExceptionAsync(ex, "Feature toggle save failed", nameof(SaveTogglesAsync));
            _dialogService.ShowError("Failed to save feature toggles. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SavePrinterAsync()
    {
        try
        {
            IsBusy = true;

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
        }
        catch (Exception ex)
        {
            await LogSettingsExceptionAsync(ex, "Printer setting save failed", nameof(SavePrinterAsync));
            _dialogService.ShowError("Failed to save printer setting. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveIndicatorAsync()
    {
        try
        {
            IsBusy = true;

            var dto = new IndicatorSettingDto
            {
                IsEnabled = IndicatorEnabled,
                IndicatorType = SelectedIndicatorType,
                CommunicationMode = SelectedCommunicationMode,
                ProtocolProfile = SelectedProtocolProfile,

                IpAddress = IpAddress,
                Port = TcpPort,

                SerialPortName = SerialPortName,
                BaudRate = BaudRate,
                Parity = Parity,
                DataBits = DataBits,
                StopBits = StopBits,

                StableHoldMilliseconds = StableHoldMilliseconds,
                ReadTimeoutMilliseconds = ReadTimeoutMilliseconds,
                MaxReadingAgeMilliseconds = MaxReadingAgeMilliseconds,
                ReconnectDelayMilliseconds = ReconnectDelayMilliseconds,
                EnableRawLogging = EnableRawLogging,

                MinAllowedWeight = MinAllowedWeight,
                MaxAllowedWeight = MaxAllowedWeight,
            };

            var result = await _settingsService.SaveIndicatorAsync(dto);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to save indicator settings.");
                return;
            }

            if (result.Warnings.Count > 0)
                _dialogService.ShowWarning(string.Join(Environment.NewLine, result.Warnings));
            else
                _dialogService.ShowInfo("Indicator settings saved successfully.");

            await LoadAsync();
        }
        catch (Exception ex)
        {
            await LogSettingsExceptionAsync(ex, "Indicator setting save failed", nameof(SaveIndicatorAsync));
            _dialogService.ShowError("Failed to save indicator settings. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveCameraAsync()
    {
        try
        {
            IsBusy = true;

            if (string.IsNullOrWhiteSpace(CameraName))
            {
                _dialogService.ShowError("Camera name is required.");
                return;
            }

            if (string.IsNullOrWhiteSpace(CameraUrl))
            {
                _dialogService.ShowError("Camera URL is required.");
                return;
            }

            if (CameraOrder <= 0)
            {
                _dialogService.ShowError("Camera order must be greater than zero.");
                return;
            }

            var result = await _settingsService.SaveCameraAsync(
                SelectedCamera?.Id,
                CameraName,
                CameraUrl,
                CameraActive,
                CameraCaptureOnSave,
                CameraOrder);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to save camera settings.");
                return;
            }

            _dialogService.ShowInfo("Camera settings saved successfully.");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            await LogSettingsExceptionAsync(ex, "Camera setting save failed", nameof(SaveCameraAsync));
            _dialogService.ShowError("Failed to save camera settings. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task LogSettingsExceptionAsync(Exception exception, string title, string methodName)
    {
        var context = new ExceptionLogContext
        {
            MethodName = methodName
        }
        .Add("IndicatorEnabled", IndicatorEnabled)
        .Add("IndicatorType", SelectedIndicatorType)
        .Add("CommunicationMode", SelectedCommunicationMode)
        .Add("SelectedPrinterName", SelectedPrinterName)
        .Add("SelectedCameraId", SelectedCamera?.Id);

        return LogSafelyAsync(_exceptionLogger, exception, title, methodName, context);
    }

    public override void Dispose()
    {
        AnprSettings.Dispose();
        TrafficLightSettings.Dispose();
        base.Dispose();
    }
}


//using System.Collections.ObjectModel;
//using TruckMate.Application.DTOs.Settings;
//using TruckMate.Application.Features.Settings.Services;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;
//using TruckMate.Presentation.Wpf.Services;

//namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

//public sealed class SuperAdminSettingsViewModel : ViewModelBase
//{
//    private readonly SystemSettingsManagementService _settingsService;
//    private readonly DialogService _dialogService;

//    public ObservableCollection<ServiceToggleDto> FeatureToggles { get; } = new();
//    public ObservableCollection<CameraSettingDto> Cameras { get; } = new();

//    private CameraSettingDto? _selectedCamera;
//    private DeviceConnectionType _connectionType;
//    private string? _ipAddress;
//    private int? _tcpPort;
//    private string? _portName;
//    private int? _baudRate;
//    private string _stringFormat = string.Empty;
//    private decimal _stabilityToleranceKg;
//    private int _stabilityDurationSeconds;

//    private string _cameraName = string.Empty;
//    private string _cameraUrl = string.Empty;
//    private bool _cameraActive = true;
//    private bool _cameraCaptureOnSave = true;
//    private int _cameraOrder = 1;

//    private bool _isBusy;

//    public Array ConnectionTypes => Enum.GetValues(typeof(DeviceConnectionType));

//    public CameraSettingDto? SelectedCamera
//    {
//        get => _selectedCamera;
//        set
//        {
//            if (SetProperty(ref _selectedCamera, value) && value is not null)
//            {
//                CameraName = value.CameraName;
//                CameraUrl = value.StreamUrl;
//                CameraActive = value.IsActive;
//                CameraCaptureOnSave = value.CaptureOnSave;
//                CameraOrder = value.CameraOrder;
//            }
//        }
//    }

//    public DeviceConnectionType ConnectionType
//    {
//        get => _connectionType;
//        set => SetProperty(ref _connectionType, value);
//    }

//    public string? IpAddress
//    {
//        get => _ipAddress;
//        set => SetProperty(ref _ipAddress, value);
//    }

//    public int? TcpPort
//    {
//        get => _tcpPort;
//        set => SetProperty(ref _tcpPort, value);
//    }

//    public string? PortName
//    {
//        get => _portName;
//        set => SetProperty(ref _portName, value);
//    }

//    public int? BaudRate
//    {
//        get => _baudRate;
//        set => SetProperty(ref _baudRate, value);
//    }

//    public string StringFormat
//    {
//        get => _stringFormat;
//        set => SetProperty(ref _stringFormat, value);
//    }

//    public decimal StabilityToleranceKg
//    {
//        get => _stabilityToleranceKg;
//        set => SetProperty(ref _stabilityToleranceKg, value);
//    }

//    public int StabilityDurationSeconds
//    {
//        get => _stabilityDurationSeconds;
//        set => SetProperty(ref _stabilityDurationSeconds, value);
//    }

//    public string CameraName
//    {
//        get => _cameraName;
//        set => SetProperty(ref _cameraName, value);
//    }

//    public string CameraUrl
//    {
//        get => _cameraUrl;
//        set => SetProperty(ref _cameraUrl, value);
//    }

//    public bool CameraActive
//    {
//        get => _cameraActive;
//        set => SetProperty(ref _cameraActive, value);
//    }

//    public bool CameraCaptureOnSave
//    {
//        get => _cameraCaptureOnSave;
//        set => SetProperty(ref _cameraCaptureOnSave, value);
//    }

//    public int CameraOrder
//    {
//        get => _cameraOrder;
//        set => SetProperty(ref _cameraOrder, value);
//    }

//    public bool IsBusy
//    {
//        get => _isBusy;
//        set
//        {
//            if (SetProperty(ref _isBusy, value))
//            {
//                RefreshCommand.RaiseCanExecuteChanged();
//                SaveIndicatorCommand.RaiseCanExecuteChanged();
//                SaveCameraCommand.RaiseCanExecuteChanged();
//                SaveToggleCommand.RaiseCanExecuteChanged();
//            }
//        }
//    }

//    public AsyncRelayCommand RefreshCommand { get; }
//    public AsyncRelayCommand SaveIndicatorCommand { get; }
//    public AsyncRelayCommand SaveCameraCommand { get; }
//    public AsyncRelayCommand SaveToggleCommand { get; }

//    public SuperAdminSettingsViewModel(
//        SystemSettingsManagementService settingsService,
//        DialogService dialogService)
//    {
//        _settingsService = settingsService;
//        _dialogService = dialogService;

//        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
//        SaveIndicatorCommand = new AsyncRelayCommand(SaveIndicatorAsync, () => !IsBusy);
//        SaveCameraCommand = new AsyncRelayCommand(SaveCameraAsync, () => !IsBusy);
//        SaveToggleCommand = new AsyncRelayCommand(SaveTogglesAsync, () => !IsBusy);
//    }

//    public async Task LoadAsync()
//    {
//        try
//        {
//            IsBusy = true;

//            FeatureToggles.Clear();
//            Cameras.Clear();

//            var toggles = await _settingsService.GetFeatureTogglesAsync();
//            if (toggles.IsSuccess && toggles.Value is not null)
//            {
//                foreach (var item in toggles.Value)
//                    FeatureToggles.Add(item);
//            }


//            EnsureMissingFeatureRows();

//            var indicator = await _settingsService.GetIndicatorAsync();
//            if (indicator.IsSuccess && indicator.Value is not null)
//            {
//                ConnectionType = indicator.Value.ConnectionType;
//                IpAddress = indicator.Value.IpAddress;
//                TcpPort = indicator.Value.TcpPort;
//                PortName = indicator.Value.PortName;
//                BaudRate = indicator.Value.BaudRate;
//                StringFormat = indicator.Value.StringFormat;
//                StabilityToleranceKg = indicator.Value.StabilityToleranceKg;
//                StabilityDurationSeconds = indicator.Value.StabilityDurationSeconds;
//            }

//            var cameras = await _settingsService.GetCamerasAsync();
//            if (cameras.IsSuccess && cameras.Value is not null)
//            {
//                foreach (var item in cameras.Value)
//                    Cameras.Add(item);
//            }


//        }
//        catch (Exception ex)
//        {
//            _dialogService.ShowError(ex.Message);
//        }
//        finally
//        {
//            IsBusy = false;
//        }
//    }

//    private async Task SaveTogglesAsync()
//    {
//        try
//        {
//            IsBusy = true;

//            foreach (var item in FeatureToggles)
//            {
//                await _settingsService.SaveFeatureToggleAsync(item.Feature, item.IsEnabled);
//            }

//            _dialogService.ShowInfo("Feature toggles saved successfully.");
//            await LoadAsync();
//        }
//        catch (Exception ex)
//        {
//            _dialogService.ShowError(ex.Message);
//        }
//        finally
//        {
//            IsBusy = false;
//        }
//    }

//    private async Task SaveIndicatorAsync()
//    {
//        try
//        {
//            IsBusy = true;

//            var result = await _settingsService.SaveIndicatorAsync(
//                ConnectionType,
//                IpAddress,
//                TcpPort,
//                PortName,
//                BaudRate,
//                StringFormat,
//                StabilityToleranceKg,
//                StabilityDurationSeconds);

//            if (!result.IsSuccess)
//            {
//                _dialogService.ShowError(result.Error ?? "Failed to save indicator settings.");
//                return;
//            }

//            _dialogService.ShowInfo("Indicator settings saved successfully.");
//            await LoadAsync();
//        }
//        catch (Exception ex)
//        {
//            _dialogService.ShowError(ex.Message);
//        }
//        finally
//        {
//            IsBusy = false;
//        }
//    }

//    private async Task SaveCameraAsync()
//    {
//        try
//        {
//            IsBusy = true;

//            if (string.IsNullOrWhiteSpace(CameraName))
//            {
//                _dialogService.ShowError("Camera name is required.");
//                return;
//            }

//            if (string.IsNullOrWhiteSpace(CameraUrl))
//            {
//                _dialogService.ShowError("Camera URL is required.");
//                return;
//            }

//            if (CameraOrder <= 0)
//            {
//                _dialogService.ShowError("Camera order must be greater than zero.");
//                return;
//            }

//            var result = await _settingsService.SaveCameraAsync(
//                SelectedCamera?.Id,
//                CameraName,
//                CameraUrl,
//                CameraActive,
//                CameraCaptureOnSave,
//                CameraOrder);

//            if (!result.IsSuccess)
//            {
//                _dialogService.ShowError(result.Error ?? "Failed to save camera settings.");
//                return;
//            }

//            _dialogService.ShowInfo("Camera settings saved successfully.");
//            await LoadAsync();
//        }
//        catch (Exception ex)
//        {
//            _dialogService.ShowError(ex.Message);
//        }
//        finally
//        {
//            IsBusy = false;
//        }
//    }

//    private void EnsureMissingFeatureRows()
//    {
//        var existing = FeatureToggles.Select(x => x.Feature).ToHashSet();

//        foreach (FeatureToggleType feature in Enum.GetValues(typeof(FeatureToggleType)))
//        {
//            if (!existing.Contains(feature))
//            {
//                FeatureToggles.Add(new ServiceToggleDto
//                {
//                    Feature = feature,
//                    IsEnabled = false
//                });
//            }
//        }

//        var ordered = FeatureToggles.OrderBy(x => x.Feature).ToList();
//        FeatureToggles.Clear();

//        foreach (var item in ordered)
//            FeatureToggles.Add(item);
//    }
//}
