using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Lights;

namespace TruckMate.Infrastructure.Hardware.Lights;

/// <summary>
/// Thread-safe singleton controller for the ESP32 serial traffic light hardware ("LEFT\n", "RIGHT\n", "IDLE\n" at
/// 115200 baud by default). Never blocks application startup and reports connection failures cleanly via Status.
/// </summary>
public sealed class SerialTrafficLightController : ITrafficLightService, IDisposable
{
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly ITrafficLightSettingsStore _settingsStore;
    private readonly ISerialPortEnumerator _portEnumerator;
    private readonly Func<string, int, ISerialPortAdapter> _portFactory;
    private readonly ILogger<SerialTrafficLightController> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _statusLock = new();

    private ISerialPortAdapter? _port;
    private TrafficLightSettings _settings = TrafficLightSettings.Disabled;
    private TrafficLightStatus _status = TrafficLightStatus.Initial;
    private bool _disposed;

    public SerialTrafficLightController(
        ITrafficLightSettingsStore settingsStore,
        ISerialPortEnumerator portEnumerator,
        Func<string, int, ISerialPortAdapter>? portFactory = null,
        ILogger<SerialTrafficLightController>? logger = null)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _portEnumerator = portEnumerator ?? throw new ArgumentNullException(nameof(portEnumerator));
        _portFactory = portFactory ?? ((portName, baudRate) => new SystemSerialPortAdapter(portName, baudRate));
        _logger = logger ?? NullLogger<SerialTrafficLightController>.Instance;
    }

    public TrafficLightStatus Status
    {
        get
        {
            lock (_statusLock)
            {
                return _status;
            }
        }
    }

    public event EventHandler<TrafficLightStatus>? StatusChanged;

    public IReadOnlyList<string> GetAvailablePorts()
    {
        try
        {
            return _portEnumerator.GetPorts();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to enumerate serial ports for traffic light controller.");
            return Array.Empty<string>();
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(loaded.Problem))
            _logger.LogWarning("Traffic light settings problem: {Problem}", loaded.Problem);

        await ApplyConfigurationAsync(loaded.Settings, cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => DisconnectAsync(cancellationToken);

    public async Task ApplyConfigurationAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            _settings = settings;

            if (!settings.IsEnabled)
            {
                ClosePortInternal();
                UpdateStatus(new TrafficLightStatus
                {
                    ConnectionState = TrafficLightConnectionState.Disabled,
                    ActiveSignal = TrafficLightSignalState.Unknown,
                    PortName = settings.PortName,
                    BaudRate = settings.BaudRate,
                    LastUpdatedUtc = DateTime.UtcNow
                });
                return;
            }

            if (string.IsNullOrWhiteSpace(settings.PortName))
            {
                ClosePortInternal();
                UpdateStatus(new TrafficLightStatus
                {
                    ConnectionState = TrafficLightConnectionState.ConnectionError,
                    ActiveSignal = TrafficLightSignalState.Unknown,
                    PortName = null,
                    BaudRate = settings.BaudRate,
                    LastError = "No serial port is configured.",
                    LastUpdatedUtc = DateTime.UtcNow
                });
                return;
            }

            await ConnectInternalAsync(settings.PortName, settings.BaudRate, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TrafficLightCommandResult> ConnectAsync(
        string portName,
        int baudRate = TrafficLightSettings.DefaultBaudRate,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            var current = Status;
            return new TrafficLightCommandResult(false, "Please select a serial port.", current);
        }

        var normalizedBaud = baudRate > 0 ? baudRate : TrafficLightSettings.DefaultBaudRate;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var snapshot = await ConnectInternalAsync(portName.Trim(), normalizedBaud, cancellationToken).ConfigureAwait(false);
            return snapshot.IsConnected
                ? new TrafficLightCommandResult(true, $"Connected to {snapshot.PortName}.", snapshot)
                : new TrafficLightCommandResult(false, snapshot.LastError ?? "Connection failed.", snapshot);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ClosePortInternal();
            var nextState = _settings.IsEnabled
                ? TrafficLightConnectionState.Disconnected
                : TrafficLightConnectionState.Disabled;

            UpdateStatus(_status with
            {
                ConnectionState = nextState,
                LastError = null,
                LastUpdatedUtc = DateTime.UtcNow
            });
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SetAllRedAsync(CancellationToken cancellationToken = default) =>
        SendSignalAsync(TrafficLightSignalState.AllRed, cancellationToken);

    public Task SetLeftGreenAsync(CancellationToken cancellationToken = default) =>
        SendSignalAsync(TrafficLightSignalState.LeftGreen, cancellationToken);

    public Task SetRightGreenAsync(CancellationToken cancellationToken = default) =>
        SendSignalAsync(TrafficLightSignalState.RightGreen, cancellationToken);

    public async Task<TrafficLightCommandResult> SendSignalAsync(
        TrafficLightSignalState state,
        CancellationToken cancellationToken = default)
    {
        string commandText;
        try
        {
            commandText = TrafficLightProtocol.ToSerialCommand(state);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return new TrafficLightCommandResult(false, ex.Message, Status);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            if (_port is not { IsOpen: true })
            {
                if (!_settings.IsEnabled)
                {
                    var disabledStatus = _status with
                    {
                        ConnectionState = TrafficLightConnectionState.Disabled,
                        LastError = "Traffic light is disabled in SuperAdmin Settings.",
                        LastUpdatedUtc = DateTime.UtcNow
                    };
                    UpdateStatus(disabledStatus);
                    return new TrafficLightCommandResult(false, disabledStatus.LastError!, disabledStatus);
                }

                if (string.IsNullOrWhiteSpace(_settings.PortName))
                {
                    var noPortStatus = _status with
                    {
                        ConnectionState = TrafficLightConnectionState.ConnectionError,
                        LastError = "No serial port is configured in SuperAdmin Settings.",
                        LastUpdatedUtc = DateTime.UtcNow
                    };
                    UpdateStatus(noPortStatus);
                    return new TrafficLightCommandResult(false, noPortStatus.LastError!, noPortStatus);
                }

                var reconnected = await ConnectInternalAsync(_settings.PortName, _settings.BaudRate, cancellationToken).ConfigureAwait(false);
                if (!reconnected.IsConnected)
                {
                    return new TrafficLightCommandResult(
                        false,
                        reconnected.LastError ?? $"ESP32 is not connected on {_settings.PortName}.",
                        reconnected);
                }
            }

            try
            {
                await Task.Run(() => _port!.WriteLine(commandText), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write traffic light command '{Command}' to serial port.", commandText);
                ClosePortInternal();
                var errorStatus = _status with
                {
                    ConnectionState = TrafficLightConnectionState.ConnectionError,
                    LastError = ex.Message,
                    LastUpdatedUtc = DateTime.UtcNow
                };
                UpdateStatus(errorStatus);
                return new TrafficLightCommandResult(false, $"ESP32 send failed: {ex.Message}", errorStatus);
            }

            var okStatus = _status with
            {
                ConnectionState = TrafficLightConnectionState.Connected,
                ActiveSignal = state,
                LastCommandText = commandText,
                LastError = null,
                LastUpdatedUtc = DateTime.UtcNow
            };
            UpdateStatus(okStatus);

            return new TrafficLightCommandResult(true, $"Sent \"{commandText}\" to ESP32 ({okStatus.PortName}).", okStatus);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<TrafficLightStatus> ConnectInternalAsync(
        string portName,
        int baudRate,
        CancellationToken cancellationToken)
    {
        ClosePortInternal();

        UpdateStatus(_status with
        {
            ConnectionState = TrafficLightConnectionState.Connecting,
            PortName = portName,
            BaudRate = baudRate,
            LastError = null,
            LastUpdatedUtc = DateTime.UtcNow
        });

        ISerialPortAdapter? port = null;
        try
        {
            port = _portFactory(portName, baudRate);
            await Task.Run(() =>
            {
                port.Open();
                port.DiscardInBuffer();
                port.DiscardOutBuffer();
            }, cancellationToken).WaitAsync(DefaultConnectTimeout, cancellationToken).ConfigureAwait(false);

            _port = port;
            var connected = _status with
            {
                ConnectionState = TrafficLightConnectionState.Connected,
                PortName = port.PortName,
                BaudRate = baudRate,
                LastError = null,
                LastUpdatedUtc = DateTime.UtcNow
            };
            UpdateStatus(connected);
            return connected;
        }
        catch (OperationCanceledException)
        {
            SafeDisposePort(port);
            throw;
        }
        catch (Exception ex)
        {
            SafeDisposePort(port);
            _logger.LogWarning(ex, "Could not connect to ESP32 traffic light on {PortName} ({BaudRate} baud).", portName, baudRate);
            var failed = _status with
            {
                ConnectionState = TrafficLightConnectionState.ConnectionError,
                PortName = portName,
                BaudRate = baudRate,
                LastError = ex.Message,
                LastUpdatedUtc = DateTime.UtcNow
            };
            UpdateStatus(failed);
            return failed;
        }
    }

    private void ClosePortInternal()
    {
        var existing = _port;
        _port = null;
        SafeDisposePort(existing);
    }

    private static void SafeDisposePort(ISerialPortAdapter? port)
    {
        if (port is null)
            return;

        try
        {
            if (port.IsOpen)
                port.Close();
        }
        catch
        {
            // Ignore errors while closing a faulted serial port.
        }
        finally
        {
            try { port.Dispose(); } catch { }
        }
    }

    private void UpdateStatus(TrafficLightStatus next)
    {
        lock (_statusLock)
        {
            _status = next;
        }
        StatusChanged?.Invoke(this, next);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(SerialTrafficLightController));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ClosePortInternal();
        _gate.Dispose();
    }
}
