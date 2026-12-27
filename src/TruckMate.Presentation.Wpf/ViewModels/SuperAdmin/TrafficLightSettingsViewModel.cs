using System.Collections.ObjectModel;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.Hardware.Services;
using TruckMate.Application.Hardware.Lights;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

/// <summary>
/// Traffic Light (ESP32 serial controller) section of the Super Admin settings screen: COM port configuration,
/// Save, Connect/Disconnect, live status, and manual Left/Right/All Red signal tests.
/// </summary>
public sealed class TrafficLightSettingsViewModel : ViewModelBase
{
    private readonly TrafficLightConfigurationService _service;
    private readonly ITrafficLightService _trafficLightService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly EventHandler<TrafficLightStatus> _statusChangedHandler;

    private bool _isEnabled;
    private string _portName = string.Empty;
    private int _baudRate = TrafficLightSettings.DefaultBaudRate;

    private string _statusText = "Disabled";
    private string _statusKind = "Idle";
    private string _activeSignalText = "Unknown";
    private string _lastErrorText = "-";
    private bool _isConnected;

    private string _message = string.Empty;
    private string _messageKind = "Info";
    private bool _isBusy;

    public TrafficLightSettingsViewModel(
        TrafficLightConfigurationService service,
        ITrafficLightService trafficLightService,
        IExceptionLogger exceptionLogger)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _trafficLightService = trafficLightService ?? throw new ArgumentNullException(nameof(trafficLightService));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        RefreshPortsCommand = new RelayCommand(RefreshPorts, () => !IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsBusy);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, () => !IsBusy && IsConnected);
        TestLeftCommand = new AsyncRelayCommand(ct => TestSignalAsync(TrafficLightSignalState.LeftGreen, ct), () => !IsBusy);
        TestRightCommand = new AsyncRelayCommand(ct => TestSignalAsync(TrafficLightSignalState.RightGreen, ct), () => !IsBusy);
        TestAllRedCommand = new AsyncRelayCommand(ct => TestSignalAsync(TrafficLightSignalState.AllRed, ct), () => !IsBusy);

        _statusChangedHandler = (_, status) => PostToUi(() => ApplyStatus(status));
        _trafficLightService.StatusChanged += _statusChangedHandler;

        ApplyStatus(_trafficLightService.Status);
    }

    public ObservableCollection<string> AvailablePorts { get; } = new();

    public IReadOnlyList<int> BaudRates { get; } = new[] { 9600, 19200, 38400, 57600, 115200, 230400 };

    public RelayCommand RefreshPortsCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand ConnectCommand { get; }
    public AsyncRelayCommand DisconnectCommand { get; }
    public AsyncRelayCommand TestLeftCommand { get; }
    public AsyncRelayCommand TestRightCommand { get; }
    public AsyncRelayCommand TestAllRedCommand { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public string PortName
    {
        get => _portName;
        set => SetProperty(ref _portName, value ?? string.Empty);
    }

    public int BaudRate
    {
        get => _baudRate;
        set => SetProperty(ref _baudRate, value > 0 ? value : TrafficLightSettings.DefaultBaudRate);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Idle, Ok, Warning or Error.</summary>
    public string StatusKind
    {
        get => _statusKind;
        private set => SetProperty(ref _statusKind, value);
    }

    public string ActiveSignalText
    {
        get => _activeSignalText;
        private set => SetProperty(ref _activeSignalText, value);
    }

    public string LastErrorText
    {
        get => _lastErrorText;
        private set => SetProperty(ref _lastErrorText, value);
    }

    public bool IsConnected
    {
        get => _isConnected;
        private set
        {
            if (SetProperty(ref _isConnected, value))
                DisconnectCommand.RaiseCanExecuteChanged();
        }
    }

    public string Message
    {
        get => _message;
        private set
        {
            if (SetProperty(ref _message, value))
                OnPropertyChanged(nameof(HasMessage));
        }
    }

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    /// <summary>Info, Success or Error.</summary>
    public string MessageKind
    {
        get => _messageKind;
        private set => SetProperty(ref _messageKind, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshPortsCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
                ConnectCommand.RaiseCanExecuteChanged();
                DisconnectCommand.RaiseCanExecuteChanged();
                TestLeftCommand.RaiseCanExecuteChanged();
                TestRightCommand.RaiseCanExecuteChanged();
                TestAllRedCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _service.GetConfigurationAsync(cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                RefreshPorts();
                ShowMessage(result.Error ?? "Traffic light settings could not be loaded.", "Error");
                return;
            }

            var config = result.Value;
            IsEnabled = config.IsEnabled;
            BaudRate = config.BaudRate;
            PortName = config.PortName;

            RefreshPorts();

            if (!string.IsNullOrWhiteSpace(config.Problem))
                ShowMessage(config.Problem, "Error");

            ApplyStatus(_trafficLightService.Status);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Traffic light settings load failed", nameof(LoadAsync));
            ShowMessage("Traffic light settings could not be loaded. The error was logged.", "Error");
        }
    }

    public void RefreshPorts()
    {
        var currentPort = PortName?.Trim() ?? string.Empty;
        var ports = _service.GetAvailablePorts();

        AvailablePorts.Clear();
        foreach (var port in ports)
            AvailablePorts.Add(port);

        if (!string.IsNullOrWhiteSpace(currentPort) &&
            !AvailablePorts.Contains(currentPort, StringComparer.OrdinalIgnoreCase))
        {
            AvailablePorts.Insert(0, currentPort);
        }

        if (string.IsNullOrWhiteSpace(currentPort) && AvailablePorts.Count > 0)
            PortName = AvailablePorts[0];
        else
            PortName = currentPort;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ShowMessage(string.Empty, "Info");

            var request = new TrafficLightConfigurationRequest
            {
                IsEnabled = IsEnabled,
                PortName = PortName,
                BaudRate = BaudRate
            };

            var result = await _service.SaveAsync(request, cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowMessage(result.Error ?? "Traffic light settings could not be saved.", "Error");
                return;
            }

            var status = result.Value;
            ApplyStatus(status);

            if (!IsEnabled)
            {
                ShowMessage("Traffic light settings saved. The traffic light controller is disabled.", "Success");
            }
            else if (status.IsConnected)
            {
                ShowMessage($"Traffic light settings saved and connected on {status.PortName}.", "Success");
            }
            else
            {
                ShowMessage(
                    $"Settings saved, but ESP32 could not connect on {PortName}: {status.LastError ?? "Unknown error"}",
                    "Error");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Traffic light settings save failed", nameof(SaveAsync));
            ShowMessage("Traffic light settings could not be saved. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ShowMessage($"Connecting to {PortName}...", "Info");

            var result = await _service.ConnectAsync(PortName, BaudRate, cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowMessage(result.Error ?? "Connection failed.", "Error");
                return;
            }

            ShowMessage(result.Value.Message, "Success");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Traffic light connect failed", nameof(ConnectAsync));
            ShowMessage("Failed to connect to the ESP32 port. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            var result = await _service.DisconnectAsync(cancellationToken);
            if (!result.IsSuccess)
            {
                ShowMessage(result.Error ?? "Disconnect failed.", "Error");
                return;
            }

            ShowMessage("Disconnected from ESP32 serial port.", "Info");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Traffic light disconnect failed", nameof(DisconnectAsync));
            ShowMessage("Failed to disconnect from the ESP32 port.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task TestSignalAsync(TrafficLightSignalState state, CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            var result = await _service.TestSignalAsync(state, cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                ShowMessage(result.Error ?? "Signal command failed.", "Error");
                return;
            }

            ShowMessage(result.Value.Message, "Success");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Traffic light test failed", nameof(TestSignalAsync));
            ShowMessage("Signal test failed unexpectedly. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyStatus(TrafficLightStatus status)
    {
        IsConnected = status.IsConnected;

        StatusText = status.ConnectionState switch
        {
            TrafficLightConnectionState.Disabled => "Disabled",
            TrafficLightConnectionState.Disconnected => "Disconnected",
            TrafficLightConnectionState.Connecting => "Connecting...",
            TrafficLightConnectionState.Connected => string.IsNullOrWhiteSpace(status.PortName)
                ? "Connected"
                : $"Connected ({status.PortName})",
            TrafficLightConnectionState.ConnectionError => "Connection Error",
            _ => status.ConnectionState.ToString()
        };

        StatusKind = status.ConnectionState switch
        {
            TrafficLightConnectionState.Connected => "Ok",
            TrafficLightConnectionState.Connecting => "Warning",
            TrafficLightConnectionState.ConnectionError => "Error",
            _ => "Idle"
        };

        ActiveSignalText = TrafficLightProtocol.ToDisplayLabel(status.ActiveSignal);
        LastErrorText = string.IsNullOrWhiteSpace(status.LastError) ? "-" : status.LastError!;
    }

    private void ShowMessage(string text, string kind)
    {
        MessageKind = kind;
        Message = text;
    }

    private static void PostToUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        _trafficLightService.StatusChanged -= _statusChangedHandler;
        SaveCommand.Cancel();
        ConnectCommand.Cancel();
        DisconnectCommand.Cancel();
        TestLeftCommand.Cancel();
        TestRightCommand.Cancel();
        TestAllRedCommand.Cancel();
        base.Dispose();
    }
}
