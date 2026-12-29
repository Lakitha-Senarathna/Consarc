using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// Manages up to two independent ANPR camera connections (Front and Back).
/// <list type="bullet">
/// <item>Start, apply, stop and dispose are serialised by a gate, and each camera slot stops its previous listener
/// before starting a new one so no slot ever overlaps two listeners (see <see cref="ActiveListenerCount"/>).</item>
/// <item>Each camera listener runs on its own thread-pool task with its own <see cref="CancellationTokenSource"/>; it
/// never touches the UI thread, SQL Server, or the indicator.</item>
/// <item>Reconnects use bounded exponential back-off with jitter; authentication failures back off for minutes and stop
/// after a few attempts so a wrong password cannot lock a camera account.</item>
/// <item>Plate events from either camera are de-duplicated per camera and published cleanly.</item>
/// </list>
/// </summary>
public sealed class AnprCameraService : IAnprCameraService, IAnprSnapshotProvider, IAnprEndpointConnectionTester, IDisposable, IAsyncDisposable
{
    private readonly IAnprSettingsStore _store;
    private readonly AnprServiceOptions _options;
    private readonly ILogger<AnprCameraService> _logger;
    private readonly IAnprEventLog _eventLog;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _statusSync = new();

    private readonly CameraSlot _frontSlot = new("Front", isFront: true);
    private readonly CameraSlot _backSlot = new("Back", isFront: false);

    private AnprServiceStatus _status = AnprServiceStatus.Initial;
    private AnprCameraSettings? _appliedSettings;
    private bool _disposed;

    private int _activeListeners;
    private long _connectionAttempts;
    private long _partsReceived;
    private long _heartbeatsReceived;
    private long _platesPublished;
    private long _duplicatesSuppressed;
    private long _ignoredEvents;
    private long _rejectedEvents;

    public AnprCameraService(
        IAnprSettingsStore store,
        AnprServiceOptions? options = null,
        ILogger<AnprCameraService>? logger = null,
        IAnprEventLog? eventLog = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _options = options ?? new AnprServiceOptions();
        _logger = logger ?? NullLogger<AnprCameraService>.Instance;
        _eventLog = eventLog ?? NullAnprEventLog.Instance;
    }

    public event EventHandler<AnprPlateDetection>? PlateDetected;
    public event EventHandler<AnprServiceStatus>? StatusChanged;

    public AnprServiceStatus Status
    {
        get { lock (_statusSync) return _status; }
    }

    // ---- diagnostics (read-only; used by tests and support) ------------------------------------------------------

    /// <summary>Number of listener tasks currently running across Front and Back cameras (0, 1, or 2).</summary>
    public int ActiveListenerCount => Volatile.Read(ref _activeListeners);
    public long ConnectionAttempts => Interlocked.Read(ref _connectionAttempts);
    public long PartsReceived => Interlocked.Read(ref _partsReceived);
    public long HeartbeatsReceived => Interlocked.Read(ref _heartbeatsReceived);
    public long PlatesPublished => Interlocked.Read(ref _platesPublished);
    public long DuplicatesSuppressed => Interlocked.Read(ref _duplicatesSuppressed);
    public long IgnoredEvents => Interlocked.Read(ref _ignoredEvents);
    public long RejectedEvents => Interlocked.Read(ref _rejectedEvents);

    // ---- IAnprCameraService --------------------------------------------------------------------------------------

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(loaded.Problem))
            _eventLog.Error("ANPR settings problem: " + loaded.Problem);

        await ApplyCoreAsync(loaded.Settings, loaded.Problem, cancellationToken).ConfigureAwait(false);
    }

    public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ApplyCoreAsync(settings, storedProblem: null, cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.WhenAll(
                StopSlotListenerAsync(_frontSlot),
                StopSlotListenerAsync(_backSlot)).ConfigureAwait(false);

            BeginNewGeneration(_frontSlot);
            BeginNewGeneration(_backSlot);
            _appliedSettings = null;

            SetSlotStatusDirect(_frontSlot, s => s with { State = AnprConnectionState.Disabled });
            SetSlotStatusDirect(_backSlot, s => s with { State = AnprConnectionState.Disabled });
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<AnprConnectionTestResult> TestConnectionAsync(
        AnprCameraSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return TestEndpointConnectionAsync(settings.FrontEndpoint, cancellationToken);
    }

    public async Task<AnprConnectionTestResult> TestEndpointConnectionAsync(
        AnprCameraEndpointSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var validation = AnprSettingsValidator.ValidateEndpoint(settings, requireComplete: true);
        if (!validation.IsValid)
            return new AnprConnectionTestResult(AnprTestOutcome.InvalidConfiguration, validation.ErrorText);

        var endpoint = AnprSettingsValidator.TryParseEndpoint(settings.CameraApiUrl);
        if (endpoint is null)
        {
            return new AnprConnectionTestResult(
                AnprTestOutcome.InvalidConfiguration,
                "Camera API URL is not a valid http:// or https:// address.");
        }

        try
        {
            using var connection = await AnprHttpStreamOpener
                .OpenAsync(settings, _options, _options.TestTimeout, cancellationToken)
                .ConfigureAwait(false);

            var detail = connection.Boundary is not null
                ? "multipart event stream"
                : "event stream";

            return new AnprConnectionTestResult(
                AnprTestOutcome.Success,
                $"Connected to the camera and authenticated. The {detail} is available. Vehicle events appear when a vehicle is detected.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var failure = AnprErrorSanitizer.FromException(ex, endpoint);
            return new AnprConnectionTestResult(failure.ToTestOutcome(), failure.Message);
        }
    }

    // ---- IAnprSnapshotProvider -----------------------------------------------------------------------------------

    public async Task<byte[]?> TryGetOrCaptureSnapshotAsync(string? vehicleNumber, CancellationToken cancellationToken = default)
    {
        var settings = await GetCurrentSettingsAsync(cancellationToken).ConfigureAwait(false);
        return await CaptureEndpointSnapshotAsync(settings.FrontEndpoint, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AnprDualSnapshotResult> TryCaptureDualSnapshotsAsync(CancellationToken cancellationToken = default)
    {
        var settings = await GetCurrentSettingsAsync(cancellationToken).ConfigureAwait(false);

        var frontTask = CaptureEndpointSnapshotAsync(settings.FrontEndpoint, cancellationToken);
        var backTask = CaptureEndpointSnapshotAsync(settings.BackCamera, cancellationToken);

        await Task.WhenAll(frontTask, backTask).ConfigureAwait(false);

        return new AnprDualSnapshotResult(frontTask.Result, backTask.Result);
    }

    private async Task<AnprCameraSettings> GetCurrentSettingsAsync(CancellationToken cancellationToken)
    {
        var settings = _appliedSettings;
        if (settings is not null)
            return settings;

        var loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        return loaded.Settings;
    }

    private async Task<byte[]?> CaptureEndpointSnapshotAsync(
        AnprCameraEndpointSettings endpointSettings,
        CancellationToken cancellationToken)
    {
        if (!endpointSettings.IsEnabled)
            return null;

        var snapshotUri = AnprHttpStreamOpener.ResolveSnapshotUri(endpointSettings);
        if (snapshotUri is null)
            return null;

        return await AnprHttpStreamOpener.TryFetchSnapshotAsync(
            endpointSettings,
            snapshotUri,
            _options.MaxSnapshotBytes,
            _options.SnapshotFetchTimeout,
            cancellationToken).ConfigureAwait(false);
    }

    // ---- lifecycle ----------------------------------------------------------------------------------------------

    private async Task ApplyCoreAsync(AnprCameraSettings settings, string? storedProblem, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            var stalePlateSeconds = AnprStalePlateProtection.IsValid(settings.StalePlateProtectionSeconds)
                ? settings.StalePlateProtectionSeconds
                : AnprStalePlateProtection.DefaultSeconds;

            _appliedSettings = settings;
            UpdateStalePlateDuration(stalePlateSeconds);

            await ApplySlotAsync(_frontSlot, settings.FrontEndpoint, storedProblem).ConfigureAwait(false);
            await ApplySlotAsync(_backSlot, settings.BackCamera, storedProblem: null).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ApplySlotAsync(
        CameraSlot slot,
        AnprCameraEndpointSettings endpointSettings,
        string? storedProblem)
    {
        slot.RedactPassword = endpointSettings.Password;

        if (endpointSettings.IsEnabled
            && slot.Listener is { Task.IsCompleted: false }
            && slot.AppliedSettings is { } previous
            && previous.SameConnectionAs(endpointSettings)
            && GetSlotStatus(slot).State == AnprConnectionState.Connected)
        {
            slot.AppliedSettings = endpointSettings;
            return;
        }

        await StopSlotListenerAsync(slot).ConfigureAwait(false);
        var generation = BeginNewGeneration(slot);
        slot.AppliedSettings = endpointSettings;

        if (!endpointSettings.IsEnabled)
        {
            SetSlotStatusDirect(slot, s => s with
            {
                State = AnprConnectionState.Disabled,
                LastError = null,
                LastErrorAtUtc = null
            });
            _logger.LogInformation("ANPR {CameraName} listener disabled.", slot.Name);
            return;
        }

        var validation = AnprSettingsValidator.ValidateEndpoint(endpointSettings, requireComplete: true);
        if (!validation.IsValid)
        {
            var message = "ANPR configuration is incomplete: " + validation.ErrorText;
            if (!string.IsNullOrWhiteSpace(storedProblem))
                message = storedProblem + " " + message;

            SetSlotStatusDirect(slot, s => s with
            {
                State = AnprConnectionState.ConnectionError,
                LastError = message,
                LastErrorAtUtc = DateTime.UtcNow
            });
            _logger.LogWarning("ANPR {CameraName} listener not started: {Reason}", slot.Name, message);
            return;
        }

        SetSlotStatusDirect(slot, s => s with
        {
            State = AnprConnectionState.Connecting,
            LastError = null,
            LastErrorAtUtc = null
        });

        var handle = new ListenerHandle(generation);
        handle.Task = Task.Run(() => RunListenerAsync(slot, endpointSettings, handle));
        slot.Listener = handle;

        _logger.LogInformation("ANPR {CameraName} listener started (generation {Generation}).", slot.Name, generation);
    }

    private async Task StopSlotListenerAsync(CameraSlot slot)
    {
        var handle = slot.Listener;
        if (handle is null)
            return;

        slot.Listener = null;
        handle.Cancel();

        try
        {
            await handle.Task!.WaitAsync(_options.StopTimeout).ConfigureAwait(false);
            handle.Dispose();
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("ANPR {CameraName} listener did not stop within {Timeout}.", slot.Name, _options.StopTimeout);
            _ = handle.Task!.ContinueWith(
                _ => handle.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private int BeginNewGeneration(CameraSlot slot)
    {
        int generation;
        lock (_statusSync)
        {
            slot.ActiveGeneration = ++slot.GenerationCounter;
            generation = slot.ActiveGeneration;
        }

        lock (slot.DuplicateSync)
        {
            slot.LastPlate = null;
            slot.LastPlateSeenUtc = DateTime.MinValue;
        }

        return generation;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    // ---- listener loop ------------------------------------------------------------------------------------------

    private async Task RunListenerAsync(CameraSlot slot, AnprCameraEndpointSettings settings, ListenerHandle handle)
    {
        var token = handle.Token;
        var generation = handle.Generation;
        Interlocked.Increment(ref _activeListeners);

        try
        {
            var attempt = 0;
            var authFailures = 0;
            var everConnected = false;

            while (!token.IsCancellationRequested)
            {
                DateTime? connectedAtUtc = null;
                AnprConnectException failure;

                try
                {
                    UpdateSlotStatus(slot, generation, s => s with
                    {
                        State = everConnected || attempt > 0 ? AnprConnectionState.Reconnecting : AnprConnectionState.Connecting
                    });

                    Interlocked.Increment(ref _connectionAttempts);
                    using var connection = await AnprHttpStreamOpener
                        .OpenAsync(settings, _options, _options.ConnectTimeout, token)
                        .ConfigureAwait(false);

                    connectedAtUtc = DateTime.UtcNow;
                    everConnected = true;
                    authFailures = 0;
                    UpdateSlotStatus(slot, generation, s => s with { State = AnprConnectionState.Connected });

                    await ReadStreamAsync(slot, connection, generation, token).ConfigureAwait(false);

                    failure = new AnprConnectException(AnprFailureKind.StreamInterrupted, "The camera closed the event stream.");
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (AnprConnectException ex)
                {
                    failure = ex;
                }
                catch (Exception ex)
                {
                    failure = AnprErrorSanitizer.FromException(ex, AnprSettingsValidator.TryParseEndpoint(settings.CameraApiUrl)!);
                    if (failure.Kind == AnprFailureKind.Other)
                        await LogUnexpectedAsync(slot, ex).ConfigureAwait(false);
                }

                if (token.IsCancellationRequested)
                    break;

                var wasConnected = connectedAtUtc is not null;
                var now = DateTime.UtcNow;

                if (failure.Kind == AnprFailureKind.Authentication)
                {
                    authFailures++;
                    var stop = authFailures >= _options.MaxAuthFailures;
                    var message = stop
                        ? failure.Message + " Automatic retries have stopped; correct the credentials and save the settings to try again."
                        : failure.Message;

                    UpdateSlotStatus(slot, generation, s => s with
                    {
                        State = AnprConnectionState.AuthenticationFailed,
                        LastError = message,
                        LastErrorAtUtc = now
                    });
                    _logger.LogWarning("ANPR {CameraName} authentication failed ({Count}/{Max}).", slot.Name, authFailures, _options.MaxAuthFailures);

                    if (stop)
                        break;

                    if (!await DelayAsync(_options.AuthFailureRetryDelay, token).ConfigureAwait(false))
                        break;

                    continue;
                }

                if (wasConnected && now - connectedAtUtc!.Value >= _options.StableConnectionThreshold)
                    attempt = 0;

                UpdateSlotStatus(slot, generation, s => s with
                {
                    State = wasConnected ? AnprConnectionState.Reconnecting : AnprConnectionState.ConnectionError,
                    LastError = failure.Message,
                    LastErrorAtUtc = now
                });

                var delay = NextBackoff(attempt++);
                _logger.LogInformation(
                    "ANPR {CameraName} connection problem ({Kind}); retrying in {Delay}.", slot.Name, failure.Kind, delay);

                if (!await DelayAsync(delay, token).ConfigureAwait(false))
                    break;
            }
        }
        catch (Exception ex)
        {
            await LogUnexpectedAsync(slot, ex).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _activeListeners);
        }
    }

    private async Task ReadStreamAsync(CameraSlot slot, AnprStreamConnection connection, int generation, CancellationToken token)
    {
        var framer = connection.CreateFramer(_options);
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(token);

        while (true)
        {
            idleCts.CancelAfter(_options.IdleTimeout);

            AnprStreamPart? part;
            try
            {
                part = await framer.ReadNextAsync(idleCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new AnprConnectException(
                    AnprFailureKind.IdleTimeout,
                    $"No data or heartbeat arrived from the camera for {_options.IdleTimeout.TotalSeconds:0} seconds.");
            }

            if (part is null)
                return;

            Interlocked.Increment(ref _partsReceived);
            ProcessPart(slot, part, generation);
        }
    }

    private void ProcessPart(CameraSlot slot, AnprStreamPart part, int generation)
    {
        if (!part.IsText || part.Body is null)
        {
            if (part.Oversized)
                Interlocked.Increment(ref _rejectedEvents);
            return;
        }

        var result = AnprEventParser.Parse(part.Body, part.ContentType);
        switch (result.Kind)
        {
            case AnprParseKind.Plate:
                HandlePlate(slot, result, generation);
                break;
            case AnprParseKind.Heartbeat:
                Interlocked.Increment(ref _heartbeatsReceived);
                break;
            case AnprParseKind.Ignored:
                Interlocked.Increment(ref _ignoredEvents);
                break;
            default:
                Interlocked.Increment(ref _rejectedEvents);
                break;
        }
    }

    private void HandlePlate(CameraSlot slot, AnprParseResult result, int generation)
    {
        var plate = result.Plate!;
        var now = DateTime.UtcNow;

        lock (slot.DuplicateSync)
        {
            if (string.Equals(slot.LastPlate, plate, StringComparison.Ordinal)
                && now - slot.LastPlateSeenUtc < _options.DuplicateWindow)
            {
                slot.LastPlateSeenUtc = now;
                Interlocked.Increment(ref _duplicatesSuppressed);
                return;
            }

            slot.LastPlate = plate;
            slot.LastPlateSeenUtc = now;
        }

        if (!UpdateSlotStatus(slot, generation, s => s with { LastPlate = plate, LastDetectedAtUtc = now }))
            return;

        Interlocked.Increment(ref _platesPublished);
        RaiseSafely(PlateDetected, new AnprPlateDetection(plate, result.RawPlate ?? plate, result.Confidence, now));
    }

    private TimeSpan NextBackoff(int attempt)
    {
        var schedule = _options.ReconnectDelays;
        var baseDelay = schedule.Count == 0
            ? TimeSpan.FromSeconds(5)
            : schedule[Math.Min(attempt, schedule.Count - 1)];

        var jitterCeiling = Math.Min(baseDelay.TotalMilliseconds * _options.JitterFraction, _options.MaxJitter.TotalMilliseconds);
        var jitter = jitterCeiling <= 0 ? 0 : Random.Shared.NextDouble() * jitterCeiling;

        return baseDelay + TimeSpan.FromMilliseconds(jitter);
    }

    private static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // ---- status and events --------------------------------------------------------------------------------------

    private AnprEndpointStatus GetSlotStatus(CameraSlot slot)
    {
        lock (_statusSync)
            return slot.Status;
    }

    private void UpdateStalePlateDuration(int seconds)
    {
        AnprServiceStatus? published = null;

        lock (_statusSync)
        {
            var next = _status with { StalePlateProtectionSeconds = seconds };
            if (next != _status)
            {
                _status = next;
                published = next;
            }
        }

        if (published is not null)
            RaiseSafely(StatusChanged, published);
    }

    private bool UpdateSlotStatus(CameraSlot slot, int generation, Func<AnprEndpointStatus, AnprEndpointStatus> update)
    {
        AnprServiceStatus? published = null;
        AnprEndpointStatus? logged = null;

        lock (_statusSync)
        {
            if (generation != slot.ActiveGeneration)
                return false;

            var nextSlot = update(slot.Status);
            if (nextSlot != slot.Status)
            {
                slot.Status = nextSlot;
                logged = nextSlot;
            }

            var nextCombined = ComposeCombinedStatus(_frontSlot.Status, _backSlot.Status, _status.StalePlateProtectionSeconds);
            if (nextCombined != _status)
            {
                _status = nextCombined;
                published = nextCombined;
            }
        }

        if (logged is not null)
            LogSlotStatus(slot, logged);

        if (published is not null)
            RaiseSafely(StatusChanged, published);

        return true;
    }

    private void SetSlotStatusDirect(CameraSlot slot, Func<AnprEndpointStatus, AnprEndpointStatus> update)
    {
        AnprServiceStatus? published = null;
        AnprEndpointStatus? logged = null;

        lock (_statusSync)
        {
            var nextSlot = update(slot.Status);
            if (nextSlot != slot.Status)
            {
                slot.Status = nextSlot;
                logged = nextSlot;
            }

            var nextCombined = ComposeCombinedStatus(_frontSlot.Status, _backSlot.Status, _status.StalePlateProtectionSeconds);
            if (nextCombined != _status)
            {
                _status = nextCombined;
                published = nextCombined;
            }
        }

        if (logged is not null)
            LogSlotStatus(slot, logged);

        if (published is not null)
            RaiseSafely(StatusChanged, published);
    }

    private static AnprServiceStatus ComposeCombinedStatus(
        AnprEndpointStatus front,
        AnprEndpointStatus back,
        int stalePlateProtectionSeconds) =>
        new()
        {
            State = front.State,
            LastPlate = front.LastPlate,
            LastDetectedAtUtc = front.LastDetectedAtUtc,
            LastError = front.LastError,
            LastErrorAtUtc = front.LastErrorAtUtc,
            StalePlateProtectionSeconds = stalePlateProtectionSeconds,
            BackCamera = back
        };

    private void LogSlotStatus(CameraSlot slot, AnprEndpointStatus status)
    {
        bool errorIsNew;

        lock (_statusSync)
        {
            if (status.State == slot.LastLoggedState && status.LastError == slot.LastLoggedError)
                return;

            errorIsNew = !string.IsNullOrWhiteSpace(status.LastError) && status.LastError != slot.LastLoggedError;
            slot.LastLoggedState = status.State;
            slot.LastLoggedError = status.LastError;
        }

        var prefix = slot.IsFront ? "State" : "Back Camera State";
        _eventLog.Info(errorIsNew ? $"{prefix}: {status.State} - {status.LastError}" : $"{prefix}: {status.State}");
    }

    private void RaiseSafely<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null)
            return;

        foreach (var subscriber in handler.GetInvocationList().Cast<EventHandler<T>>())
        {
            try
            {
                subscriber(this, args);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An ANPR event subscriber threw an exception.");
            }
        }
    }

    private Task LogUnexpectedAsync(CameraSlot slot, Exception exception)
    {
        _logger.LogError(exception, "Unexpected ANPR {CameraName} service error.", slot.Name);

        var password = slot.RedactPassword;
        var message = exception.Message;
        if (!string.IsNullOrEmpty(password))
            message = message.Replace(password, "***", StringComparison.Ordinal);

        _eventLog.Error($"Unexpected error in the ANPR {slot.Name} listener: {exception.GetType().Name}: {message}");
        return Task.CompletedTask;
    }

    // ---- disposal -----------------------------------------------------------------------------------------------

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            _disposed = true;
            await Task.WhenAll(
                StopSlotListenerAsync(_frontSlot),
                StopSlotListenerAsync(_backSlot)).ConfigureAwait(false);
            BeginNewGeneration(_frontSlot);
            BeginNewGeneration(_backSlot);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        Task.Run(() => DisposeAsync().AsTask()).GetAwaiter().GetResult();
    }

    private sealed class CameraSlot
    {
        public CameraSlot(string name, bool isFront)
        {
            Name = name;
            IsFront = isFront;
        }

        public string Name { get; }
        public bool IsFront { get; }
        public object DuplicateSync { get; } = new();

        public ListenerHandle? Listener { get; set; }
        public AnprCameraEndpointSettings? AppliedSettings { get; set; }
        public AnprEndpointStatus Status { get; set; } = AnprEndpointStatus.Initial;
        public int ActiveGeneration { get; set; }
        public int GenerationCounter { get; set; }
        public string? LastPlate { get; set; }
        public DateTime LastPlateSeenUtc { get; set; }
        public volatile string? RedactPassword;
        public AnprConnectionState LastLoggedState { get; set; } = AnprConnectionState.Disabled;
        public string? LastLoggedError { get; set; }
    }

    private sealed class ListenerHandle : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();

        public ListenerHandle(int generation)
        {
            Generation = generation;
        }

        public int Generation { get; }
        public Task? Task { get; set; }
        public CancellationToken Token => _cts.Token;

        public void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose() => _cts.Dispose();
    }
}
