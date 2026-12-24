using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Net.Sockets;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Hardware.Indicator.Agent;

public sealed class IndicatorAgent : IIndicatorAgent
{
    private const int MaxBufferLength = 8192;
    private static readonly TimeSpan RawLogThrottle = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PartialFrameExpiry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MaxReconnectBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OperationalEventThrottle = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Outer bound for one transport connect attempt. It is deliberately a little longer than the
    /// transports' own connect timeouts (5s) and only acts as a safety net for a transport that ignores
    /// cancellation, so startup, Reload and Reconnect can never wait unboundedly on an offline indicator.
    /// </summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(3);

    private readonly TimeSpan _connectTimeout;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _incidentLogLock = new(1, 1);
    private readonly object _operationalEventSync = new();
    private readonly Dictionary<string, DateTime> _lastOperationalEvents = new(StringComparer.Ordinal);

    private readonly IIndicatorStateStore _stateStore;
    private readonly IIndicatorComponentResolver _resolver;
    private readonly IIndicatorErrorReporter _errorReporter;

    private IIndicatorTransport? _transport;
    private IIndicatorFrameParser? _parser;
    private IIndicatorStabilityPolicy? _stabilityPolicy;
    private CancellationTokenSource? _supervisorCts;
    private Task? _supervisorTask;

    private string _buffer = string.Empty;
    private DateTime? _bufferStartedAtUtc;
    private IndicatorSettingDto? _settings;
    private DateTime _lastRawLogUtc = DateTime.MinValue;
    private DateTime _lastStaleLogUtc = DateTime.MinValue;
    private int _reconnectFailures;

    public IndicatorConnectionState CurrentState => _stateStore.CurrentConnectionState;

    public event EventHandler<IndicatorReading>? ReadingUpdated
    {
        add => _stateStore.ReadingChanged += value;
        remove => _stateStore.ReadingChanged -= value;
    }

    public event EventHandler<IndicatorConnectionState>? StateChanged
    {
        add => _stateStore.ConnectionStateChanged += value;
        remove => _stateStore.ConnectionStateChanged -= value;
    }

    public IndicatorAgent(
        IIndicatorStateStore stateStore,
        IIndicatorComponentResolver resolver,
        IIndicatorErrorReporter errorReporter,
        IServiceScopeFactory scopeFactory,
        TimeSpan? connectTimeout = null)
    {
        _stateStore = stateStore;
        _resolver = resolver;
        _errorReporter = errorReporter;
        _scopeFactory = scopeFactory;
        _connectTimeout = connectTimeout is { } value && value > TimeSpan.Zero
            ? value
            : DefaultConnectTimeout;
    }

    private async Task ConnectTransportBoundedAsync(IIndicatorTransport transport, CancellationToken cancellationToken)
    {
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(_connectTimeout);

        var connectTask = transport.ConnectAsync(connectCts.Token);
        try
        {
            // WaitAsync enforces the bound even when the transport never observes the token.
            // On timeout it throws TimeoutException, which the callers treat as "indicator unreachable".
            await connectTask.WaitAsync(_connectTimeout, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The transport honoured our linked token first (timeout), not the caller's cancellation.
            throw new TimeoutException(
                $"Indicator connect timed out after {_connectTimeout.TotalSeconds:0.##}s.");
        }
        catch (TimeoutException)
        {
            // Make sure a connect that is still running is told to stop and a late fault is observed.
            connectCts.Cancel();
            _ = connectTask.ContinueWith(
                static t => { _ = t.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            _settings = await LoadSettingsFromDatabaseAsync(cancellationToken);
            await StartInternalAsync(cancellationToken);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await StopSupervisorAsync(cancellationToken);
        await DisposeTransportAsync(cancellationToken);

        _buffer = string.Empty;
        _bufferStartedAtUtc = null;
        _parser = null;
        _stabilityPolicy = null;

        _stateStore.MarkReadingUnavailable(
            IndicatorHealthStatus.Offline,
            "Indicator stopped.");

        await LogHardwareIncidentAsync(
            HardwareActionType.Disconnected,
            "Indicator stopped.",
            cancellationToken);
    }

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            await StopAsync(cancellationToken);
            _settings = await LoadSettingsFromDatabaseAsync(cancellationToken);
            await StartInternalAsync(cancellationToken);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task<IndicatorSettingDto?> LoadSettingsFromDatabaseAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIndicatorSettingRepository>();

        var entity = await repo.GetCurrentAsync(cancellationToken);
        if (entity is null)
            return null;

        return new IndicatorSettingDto
        {
            IsEnabled = entity.IsEnabled,
            IndicatorType = entity.IndicatorType,
            CommunicationMode = entity.CommunicationMode,
            ProtocolProfile = entity.ProtocolProfile,
            SerialPortName = entity.SerialPortName,
            BaudRate = entity.BaudRate,
            Parity = entity.Parity,
            DataBits = entity.DataBits,
            StopBits = entity.StopBits,
            IpAddress = entity.IpAddress,
            Port = entity.Port,
            StableHoldMilliseconds = entity.StableHoldMilliseconds,
            ReadTimeoutMilliseconds = entity.ReadTimeoutMilliseconds,
            MaxReadingAgeMilliseconds = entity.MaxReadingAgeMilliseconds,
            ReconnectDelayMilliseconds = entity.ReconnectDelayMilliseconds,
            EnableRawLogging = entity.EnableRawLogging
        };
    }

    private async Task StartInternalAsync(CancellationToken cancellationToken)
    {
        if (_settings is null || !_settings.IsEnabled)
        {
            _stateStore.MarkReadingUnavailable(
                IndicatorHealthStatus.Offline,
                "Indicator disabled.");
            return;
        }

        try
        {
            SetConnectionState(
                IndicatorHealthStatus.Connecting,
                "Connecting to indicator...");

            CreateComponents();
            await ConnectTransportBoundedAsync(_transport!, cancellationToken);

            _reconnectFailures = 0;
            SetConnectionState(
                IndicatorHealthStatus.Online,
                "Indicator connected.");

            await LogHardwareIncidentAsync(
                HardwareActionType.Connected,
                "Indicator connected.",
                cancellationToken);

            StartSupervisor(cancellationToken);
        }
        catch (Exception ex) when (IsExpectedConnectivityException(ex))
        {
            await DisposeTransportAsync(cancellationToken);
            _stateStore.MarkReadingUnavailable(
                IndicatorHealthStatus.Offline,
                "Indicator is unreachable. Reconnect will retry in the background.",
                ex.Message);

            await RecordExpectedConnectivityStateAsync("startup", ex, cancellationToken);

            StartSupervisor(cancellationToken);
        }
        catch (Exception ex) when (IsRecoverableTransportException(ex))
        {
            await DisposeTransportAsync(cancellationToken);
            _stateStore.MarkReadingUnavailable(
                IndicatorHealthStatus.Faulted,
                "Indicator transport could not start. Reconnect will retry in the background.",
                ex.Message);

            await ReportIndicatorErrorAsync(
                "Indicator.Start.Transport",
                ex.Message,
                ex.ToString(),
                cancellationToken);

            StartSupervisor(cancellationToken);
        }
        catch (Exception ex)
        {
            await DisposeTransportAsync(cancellationToken);
            _stateStore.MarkReadingUnavailable(
                IndicatorHealthStatus.Faulted,
                "Indicator start failed.",
                ex.Message);

            await ReportIndicatorErrorAsync(
                "Indicator.Start",
                ex.Message,
                ex.ToString(),
                cancellationToken);
            await LogHardwareIncidentAsync(
                HardwareActionType.Faulted,
                $"Indicator start failed: {ex.Message}",
                cancellationToken);

            StartSupervisor(cancellationToken);
        }
    }

    private async void OnTransportDataReceived(object? sender, string chunk)
    {
        try
        {
            await HandleTransportDataReceivedAsync(chunk, CancellationToken.None);
        }
        catch (Exception ex)
        {
            await HandleParserFailureAsync(ex, CancellationToken.None);
        }
    }

    private async Task HandleTransportDataReceivedAsync(string chunk, CancellationToken cancellationToken)
    {
        if (_parser is null || _stabilityPolicy is null || _settings is null)
            return;

        var now = DateTime.UtcNow;
        if (string.IsNullOrEmpty(_buffer))
            _bufferStartedAtUtc = now;

        _buffer += chunk;
        if (_buffer.Length > MaxBufferLength)
        {
            ResetParserBuffer();
            _stateStore.MarkReadingUnavailable(
                IndicatorHealthStatus.Faulted,
                "Indicator buffer overflow; parser was reset.",
                "Indicator raw buffer exceeded safe size.");

            await ReportIndicatorErrorAsync(
                "Indicator.BufferOverflow",
                "Indicator raw buffer exceeded safe size.",
                $"Buffer exceeded {MaxBufferLength} characters.",
                cancellationToken);
            await LogHardwareIncidentAsync(
                HardwareActionType.ParseFailure,
                $"Indicator raw buffer exceeded {MaxBufferLength} characters; parser reset.",
                cancellationToken);
            return;
        }

        var parsed = _parser.Parse(ref _buffer, now);
        if (parsed.Count == 0)
        {
            await ExpirePartialFrameIfNeededAsync(now, cancellationToken);
            return;
        }

        _bufferStartedAtUtc = string.IsNullOrEmpty(_buffer) ? null : now;

        foreach (var item in parsed)
        {
            await TryLogRawFrameAsync(item.RawFrame, cancellationToken);

            var stable = _stabilityPolicy.Evaluate(item, item.ReceivedAtUtc);
            var reading = new IndicatorReading
            {
                IndicatorType = _settings.IndicatorType,
                ParserName = _parser.Name,
                Weight = item.Weight,
                DisplayWeight = item.DisplayWeight,
                Unit = item.Unit,
                IsStable = stable.IsStable,
                IsOnline = true,
                DeviceStableFlag = stable.DeviceStableFlag,
                HealthStatus = IndicatorHealthStatus.Online,
                RawFrame = item.RawFrame,
                StatusToken = item.StatusToken,
                ReceivedAtUtc = item.ReceivedAtUtc
            };

            _stateStore.SetReading(reading);
            SetConnectionState(
                IndicatorHealthStatus.Online,
                "Receiving data.",
                lastDataReceivedUtc: item.ReceivedAtUtc);
        }
    }

    private async Task ExpirePartialFrameIfNeededAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_buffer) ||
            !_bufferStartedAtUtc.HasValue ||
            nowUtc - _bufferStartedAtUtc.Value <= PartialFrameExpiry)
        {
            return;
        }

        var preview = _buffer.Length > 100 ? _buffer[..100] : _buffer;
        ResetParserBuffer();

        SetConnectionState(
            IndicatorHealthStatus.Degraded,
            "Indicator parser reset stale partial frame.",
            errorMessage: "Partial frame expired.");

        await LogHardwareIncidentAsync(
            HardwareActionType.ParseFailure,
            $"Stale partial indicator frame expired and was discarded: {preview}",
            cancellationToken);
    }

    private async Task HandleParserFailureAsync(Exception ex, CancellationToken cancellationToken)
    {
        ResetParserBuffer();
        _stateStore.MarkReadingUnavailable(
            IndicatorHealthStatus.Faulted,
            "Indicator parser faulted; reading marked unavailable.",
            ex.Message);

        await ReportIndicatorErrorAsync(
            "Indicator.Parse",
            ex.Message,
            ex.ToString(),
            cancellationToken);
        await LogHardwareIncidentAsync(
            HardwareActionType.ParseFailure,
            $"Indicator parse failure: {ex.Message}",
            cancellationToken);
    }

    private async void OnTransportStatusChanged(object? sender, string status)
    {
        try
        {
            var isError = status.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                          status.Contains("disconnected", StringComparison.OrdinalIgnoreCase);

            if (isError)
            {
                ResetParserBuffer();
                _stateStore.MarkReadingUnavailable(
                    IndicatorHealthStatus.Offline,
                    status,
                    status);

                await RecordExpectedConnectivityStateAsync("transport status", null, CancellationToken.None);
                return;
            }

            SetConnectionState(
                IndicatorHealthStatus.Online,
                status);
        }
        catch (Exception ex)
        {
            await ReportIndicatorErrorAsync(
                "Indicator.Status",
                ex.Message,
                ex.ToString(),
                CancellationToken.None);
        }
    }

    private void StartSupervisor(CancellationToken cancellationToken)
    {
        _supervisorCts?.Cancel();
        _supervisorCts?.Dispose();

        _supervisorCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _supervisorTask = Task.Run(() => SupervisorLoopAsync(_supervisorCts.Token), _supervisorCts.Token);
    }

    private async Task StopSupervisorAsync(CancellationToken cancellationToken)
    {
        var supervisorTask = _supervisorTask;
        _supervisorTask = null;

        _supervisorCts?.Cancel();
        _supervisorCts?.Dispose();
        _supervisorCts = null;

        if (supervisorTask is not null)
        {
            try { await supervisorTask.WaitAsync(cancellationToken); }
            catch { }
        }
    }

    private async Task SupervisorLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var settings = _settings;
                if (settings is null || !settings.IsEnabled)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                    continue;
                }

                var maxReadingAge = GetMaxReadingAge(settings);
                await ExpirePartialFrameIfNeededAsync(DateTime.UtcNow, cancellationToken);

                if (_stateStore.MarkStaleIfOlderThan(maxReadingAge, DateTime.UtcNow))
                {
                    await LogStaleReadingAsync(cancellationToken);
                }

                var state = _stateStore.CurrentConnectionState;
                var noDataTimedOut = state.HealthStatus == IndicatorHealthStatus.Online &&
                                     !state.LastDataReceivedUtc.HasValue &&
                                     DateTime.UtcNow - state.LastUpdatedUtc > maxReadingAge;
                if (noDataTimedOut)
                {
                    _stateStore.MarkReadingUnavailable(
                        IndicatorHealthStatus.Stale,
                        "Indicator connected but no fresh data has been received.");
                    await LogStaleReadingAsync(cancellationToken);
                }

                var shouldReconnect = state.HealthStatus is IndicatorHealthStatus.Faulted or IndicatorHealthStatus.Stale ||
                                      noDataTimedOut ||
                                      _transport?.IsConnected != true;

                if (!shouldReconnect)
                {
                    await Task.Delay(GetBaseReconnectDelay(settings), cancellationToken);
                    continue;
                }

                var backoff = GetReconnectBackoff(settings);
                SetConnectionState(
                    IndicatorHealthStatus.Reconnecting,
                    $"Reconnecting to indicator in {backoff.TotalSeconds:N0}s...",
                    errorMessage: state.LastErrorMessage);

                await Task.Delay(backoff, cancellationToken);
                await ReconnectTransportAsync(cancellationToken);
                _reconnectFailures = 0;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (IsExpectedConnectivityException(ex))
            {
                _reconnectFailures++;
                _stateStore.MarkReadingUnavailable(
                    IndicatorHealthStatus.Offline,
                    "Indicator is unreachable. Reconnect will continue in the background.",
                    ex.Message);

                await RecordExpectedConnectivityStateAsync("reconnect", ex, cancellationToken);
            }
            catch (Exception ex) when (IsRecoverableTransportException(ex))
            {
                _reconnectFailures++;
                _stateStore.MarkReadingUnavailable(
                    IndicatorHealthStatus.Faulted,
                    "Indicator transport failed. Reconnect will continue in the background.",
                    ex.Message);

                await ReportIndicatorErrorAsync(
                    "Indicator.Reconnect.Transport",
                    ex.Message,
                    ex.ToString(),
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _reconnectFailures++;
                _stateStore.MarkReadingUnavailable(
                    IndicatorHealthStatus.Faulted,
                    "Indicator reconnect failed.",
                    ex.Message);

                await ReportIndicatorErrorAsync(
                    "Indicator.Reconnect",
                    ex.Message,
                    ex.ToString(),
                    CancellationToken.None);
                await LogHardwareIncidentAsync(
                    HardwareActionType.Faulted,
                    $"Indicator reconnect failed: {ex.Message}",
                    CancellationToken.None);
            }
        }
    }

    private async Task ReconnectTransportAsync(CancellationToken cancellationToken)
    {
        if (_settings is null)
            return;

        await DisposeTransportAsync(cancellationToken);

        ResetParserBuffer();
        CreateComponents();
        await ConnectTransportBoundedAsync(_transport!, cancellationToken);

        SetConnectionState(
            IndicatorHealthStatus.Online,
            "Indicator reconnected.");

        await LogHardwareIncidentAsync(
            HardwareActionType.Reconnected,
            "Indicator reconnected.",
            cancellationToken);
    }

    private void CreateComponents()
    {
        if (_settings is null)
            throw new InvalidOperationException("Indicator settings are not loaded.");

        _parser = _resolver.CreateParser(_settings);
        _stabilityPolicy = _resolver.CreateStabilityPolicy(_settings);
        _transport = _resolver.CreateTransport(_settings);

        _transport.DataReceived += OnTransportDataReceived;
        _transport.StatusChanged += OnTransportStatusChanged;
    }

    private async Task DisposeTransportAsync(CancellationToken cancellationToken)
    {
        if (_transport is null)
            return;

        _transport.DataReceived -= OnTransportDataReceived;
        _transport.StatusChanged -= OnTransportStatusChanged;

        var transport = _transport;
        try
        {
            await WaitBoundedAsync(transport.DisconnectAsync(cancellationToken), cancellationToken);
        }
        finally
        {
            try
            {
                await WaitBoundedAsync(transport.DisposeAsync().AsTask(), cancellationToken);
            }
            finally
            {
                _transport = null;
            }
        }
    }

    private static async Task WaitBoundedAsync(Task task, CancellationToken cancellationToken)
    {
        try
        {
            await task.WaitAsync(DisconnectTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            // A transport that cannot disconnect in time (e.g. a hung serial driver) must not freeze the caller.
            // Abandon it; its late completion is observed so it cannot become an unobserved task exception.
            _ = task.ContinueWith(
                static t => { _ = t.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            global::System.Diagnostics.Trace.TraceWarning("TruckMate indicator transport did not close in time and was abandoned.");
        }
    }

    private void ResetParserBuffer()
    {
        _buffer = string.Empty;
        _bufferStartedAtUtc = null;
        _parser?.Reset();
    }

    private void SetConnectionState(
        IndicatorHealthStatus healthStatus,
        string statusMessage,
        DateTime? lastDataReceivedUtc = null,
        string? errorMessage = null)
    {
        var current = _stateStore.CurrentConnectionState;
        _stateStore.SetConnectionState(new IndicatorConnectionState
        {
            HealthStatus = healthStatus,
            StatusMessage = statusMessage,
            LastUpdatedUtc = DateTime.UtcNow,
            LastDataReceivedUtc = lastDataReceivedUtc ?? current.LastDataReceivedUtc,
            LastErrorMessage = errorMessage ?? current.LastErrorMessage
        });
    }

    private async Task TryLogRawFrameAsync(string rawFrame, CancellationToken cancellationToken)
    {
        if (_settings?.EnableRawLogging != true || string.IsNullOrWhiteSpace(rawFrame))
            return;

        var now = DateTime.UtcNow;
        if (now - _lastRawLogUtc < RawLogThrottle)
            return;

        _lastRawLogUtc = now;
        var safeFrame = rawFrame.Length > 900 ? rawFrame[..900] : rawFrame;
        await LogHardwareIncidentAsync(
            HardwareActionType.Heartbeat,
            $"Raw frame: {safeFrame}",
            cancellationToken);
    }

    private async Task LogStaleReadingAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (now - _lastStaleLogUtc < TimeSpan.FromSeconds(30))
            return;

        _lastStaleLogUtc = now;
        await LogHardwareIncidentAsync(
            HardwareActionType.StaleReading,
            "Indicator reading exceeded max age and was marked stale.",
            cancellationToken);
    }

    private async Task LogHardwareIncidentAsync(
        HardwareActionType actionType,
        string description,
        CancellationToken cancellationToken)
    {
        await _incidentLogLock.WaitAsync(cancellationToken);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IHardwareLogRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var safeDescription = description.Length > 950 ? description[..950] : description;

            await repository.AddAsync(
                new HardwareLog("Indicator", actionType, safeDescription),
                cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            await ReportIndicatorErrorAsync(
                "Indicator.HardwareLogging",
                ex.Message,
                ex.ToString(),
                CancellationToken.None);
        }
        finally
        {
            _incidentLogLock.Release();
        }
    }

    private async Task ReportIndicatorErrorAsync(
        string category,
        string message,
        string? details,
        CancellationToken cancellationToken)
    {
        try
        {
            await _errorReporter.ReportAsync(
                "IndicatorAgent",
                category,
                message,
                details,
                cancellationToken);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(
                $"[INDICATOR ERROR] Category={category}, Message={message}, Details={details}");
        }
    }

    private async Task RecordExpectedConnectivityStateAsync(
        string phase,
        Exception? exception,
        CancellationToken cancellationToken)
    {
        var endpoint = GetSafeEndpointIdentity();
        var socketError = GetSocketError(exception);
        var errorIdentity = socketError?.ToString() ?? exception?.GetType().Name ?? "TransportStatus";
        var key = $"Indicator.Offline|{endpoint}|{errorIdentity}";
        var now = DateTime.UtcNow;

        lock (_operationalEventSync)
        {
            if (_lastOperationalEvents.TryGetValue(key, out var lastReported) &&
                now - lastReported < OperationalEventThrottle)
            {
                return;
            }

            _lastOperationalEvents[key] = now;
            if (_lastOperationalEvents.Count > 32)
            {
                var oldest = _lastOperationalEvents.MinBy(x => x.Value);
                _lastOperationalEvents.Remove(oldest.Key);
            }
        }

        global::System.Diagnostics.Trace.TraceWarning(
            "TruckMate indicator offline | Phase={0}; Endpoint={1}; Error={2}; Message={3}",
            phase,
            endpoint,
            errorIdentity,
            exception?.Message ?? "Transport reported an offline state.");

        await LogHardwareIncidentAsync(
            HardwareActionType.Disconnected,
            $"Indicator offline during {phase}. Endpoint={endpoint}; Error={errorIdentity}.",
            cancellationToken);
    }

    private string GetSafeEndpointIdentity()
    {
        if (_settings is null)
            return "<not configured>";

        return _settings.CommunicationMode == IndicatorCommunicationMode.Network
            ? $"{_settings.IpAddress ?? "<missing>"}:{_settings.Port?.ToString() ?? "<missing>"}"
            : _settings.SerialPortName ?? "<missing serial port>";
    }

    private static SocketError? GetSocketError(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SocketException socketException)
                return socketException.SocketErrorCode;
        }

        return null;
    }

    private static TimeSpan GetMaxReadingAge(IndicatorSettingDto settings)
    {
        return TimeSpan.FromMilliseconds(Math.Max(settings.MaxReadingAgeMilliseconds, 500));
    }

    private static TimeSpan GetBaseReconnectDelay(IndicatorSettingDto settings)
    {
        return TimeSpan.FromMilliseconds(Math.Max(settings.ReconnectDelayMilliseconds, 1000));
    }

    private TimeSpan GetReconnectBackoff(IndicatorSettingDto settings)
    {
        var baseDelay = GetBaseReconnectDelay(settings);
        var multiplier = Math.Pow(2, Math.Clamp(_reconnectFailures, 0, 6));
        var milliseconds = Math.Min(baseDelay.TotalMilliseconds * multiplier, MaxReconnectBackoff.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    private static bool IsRecoverableTransportException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SocketException or TimeoutException or IOException or InvalidOperationException or ObjectDisposedException)
                return true;
        }

        return false;
    }

    private static bool IsExpectedConnectivityException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException or IOException)
                return true;

            if (current is SocketException socketException &&
                socketException.SocketErrorCode is
                    SocketError.ConnectionRefused or
                    SocketError.HostNotFound or
                    SocketError.HostUnreachable or
                    SocketError.NetworkUnreachable or
                    SocketError.TimedOut or
                    SocketError.ConnectionReset or
                    SocketError.ConnectionAborted or
                    SocketError.NetworkDown or
                    SocketError.NotConnected or
                    SocketError.Shutdown)
            {
                return true;
            }
        }

        return false;
    }
}
