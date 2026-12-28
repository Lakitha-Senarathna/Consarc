using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// The one managed connection to the ANPR camera.
/// <list type="bullet">
/// <item>Start, apply, stop and dispose are serialised by a gate, and the previous listener is fully stopped before a new
/// one starts, so there is never more than one listener (see <see cref="ActiveListenerCount"/>).</item>
/// <item>The listener runs on its own thread-pool task with its own <see cref="CancellationTokenSource"/>; it never touches
/// the UI thread, SQL Server, or the indicator.</item>
/// <item>Reconnects use bounded exponential back-off with jitter; authentication failures back off for minutes and stop
/// after a few attempts so a wrong password cannot lock the camera account.</item>
/// <item>Plate events are de-duplicated and raised synchronously on the listener task; no queue exists to grow.</item>
/// </list>
/// </summary>
public sealed class AnprCameraService : IAnprCameraService, IAnprSnapshotProvider, IDisposable, IAsyncDisposable
{
    private readonly IAnprSettingsStore _store;
    private readonly AnprServiceOptions _options;
    private readonly ILogger<AnprCameraService> _logger;
    private readonly IAnprEventLog _eventLog;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _statusSync = new();
    private readonly object _duplicateSync = new();
    private readonly object _snapshotSync = new();

    private ListenerHandle? _listener;
    private AnprServiceStatus _status = AnprServiceStatus.Initial;
    private int _activeGeneration;
    private int _generationCounter;
    private bool _disposed;

    private string? _lastPlate;
    private DateTime _lastPlateSeenUtc;
    private string? _latestEventPlate;
    private DateTime _latestEventUtc;
    private CapturedSnapshot? _latestSnapshot;
    private volatile string? _redactPassword;
    private AnprCameraSettings? _appliedSettings;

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

    /// <summary>Number of listener tasks currently running. Always 0 or 1.</summary>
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

        // A configuration problem (unreadable credentials, unusable access group, ...) is always visible in the local log.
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
            await StopListenerAsync().ConfigureAwait(false);
            BeginNewGeneration();
            _appliedSettings = null;
            SetStatusDirect(s => s with { State = AnprConnectionState.Disabled });
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AnprConnectionTestResult> TestConnectionAsync(
        AnprCameraSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var validation = AnprSettingsValidator.Validate(settings, requireComplete: true);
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
            // Temporary connection: opened, checked and disposed right here. It is independent of the listener.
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

    // ---- lifecycle ----------------------------------------------------------------------------------------------

    private async Task ApplyCoreAsync(AnprCameraSettings settings, string? storedProblem, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();

            _redactPassword = settings.Password;

            var stalePlateSeconds = AnprStalePlateProtection.IsValid(settings.StalePlateProtectionSeconds)
                ? settings.StalePlateProtectionSeconds
                : AnprStalePlateProtection.DefaultSeconds;

            // Only the stale-plate duration changed and the camera connection is healthy: keep the listener and the open
            // stream untouched and just publish the new value. No reconnect, nothing for the operator to notice.
            if (settings.IsEnabled
                && _listener is { Task.IsCompleted: false }
                && _appliedSettings is { } previous
                && previous.SameConnectionAs(settings)
                && Status.State == AnprConnectionState.Connected)
            {
                _appliedSettings = settings;
                SetStatusDirect(s => s with { StalePlateProtectionSeconds = stalePlateSeconds });
                _eventLog.Info($"Stale plate protection duration is now {stalePlateSeconds} s (connection kept).");
                return;
            }

            // Old listener first, completely, so two listeners can never overlap.
            await StopListenerAsync().ConfigureAwait(false);
            var generation = BeginNewGeneration();
            _appliedSettings = settings;

            if (!settings.IsEnabled)
            {
                SetStatusDirect(s => s with
                {
                    State = AnprConnectionState.Disabled,
                    LastError = null,
                    LastErrorAtUtc = null,
                    StalePlateProtectionSeconds = stalePlateSeconds
                });
                _logger.LogInformation("ANPR service disabled.");
                return;
            }

            var validation = AnprSettingsValidator.Validate(settings, requireComplete: true);
            if (!validation.IsValid)
            {
                var message = "ANPR configuration is incomplete: " + validation.ErrorText;
                if (!string.IsNullOrWhiteSpace(storedProblem))
                    message = storedProblem + " " + message;

                SetStatusDirect(s => s with
                {
                    State = AnprConnectionState.ConnectionError,
                    LastError = message,
                    LastErrorAtUtc = DateTime.UtcNow,
                    StalePlateProtectionSeconds = stalePlateSeconds
                });
                _logger.LogWarning("ANPR service not started: {Reason}", message);
                return;
            }

            SetStatusDirect(s => s with
            {
                State = AnprConnectionState.Connecting,
                LastError = null,
                LastErrorAtUtc = null,
                StalePlateProtectionSeconds = stalePlateSeconds
            });

            var handle = new ListenerHandle(generation);
            handle.Task = Task.Run(() => RunListenerAsync(settings, handle));
            _listener = handle;

            _logger.LogInformation("ANPR listener started (generation {Generation}).", generation);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopListenerAsync()
    {
        var handle = _listener;
        if (handle is null)
            return;

        _listener = null;
        handle.Cancel();

        try
        {
            await handle.Task!.WaitAsync(_options.StopTimeout).ConfigureAwait(false);
            handle.Dispose();
        }
        catch (TimeoutException)
        {
            // Should not happen: every await in the listener observes the token. The generation check still guarantees the
            // stale task can no longer publish, and the token source is released once it finally ends.
            _logger.LogWarning("ANPR listener did not stop within {Timeout}.", _options.StopTimeout);
            _ = handle.Task!.ContinueWith(
                _ => handle.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private int BeginNewGeneration()
    {
        lock (_statusSync)
        {
            _activeGeneration = ++_generationCounter;
        }

        lock (_duplicateSync)
        {
            _lastPlate = null;
            _lastPlateSeenUtc = DateTime.MinValue;
        }

        lock (_snapshotSync)
        {
            _latestEventPlate = null;
            _latestEventUtc = DateTime.MinValue;
            _latestSnapshot = null;
        }

        return _activeGeneration;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    // ---- listener loop ------------------------------------------------------------------------------------------

    private async Task RunListenerAsync(AnprCameraSettings settings, ListenerHandle handle)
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
                    UpdateStatus(generation, s => s with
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
                    UpdateStatus(generation, s => s with { State = AnprConnectionState.Connected });

                    await ReadStreamAsync(connection, generation, token).ConfigureAwait(false);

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
                        await LogUnexpectedAsync(ex).ConfigureAwait(false);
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

                    UpdateStatus(generation, s => s with
                    {
                        State = AnprConnectionState.AuthenticationFailed,
                        LastError = message,
                        LastErrorAtUtc = now
                    });
                    _logger.LogWarning("ANPR authentication failed ({Count}/{Max}).", authFailures, _options.MaxAuthFailures);

                    if (stop)
                        break;

                    if (!await DelayAsync(_options.AuthFailureRetryDelay, token).ConfigureAwait(false))
                        break;

                    continue;
                }

                if (wasConnected && now - connectedAtUtc!.Value >= _options.StableConnectionThreshold)
                    attempt = 0;

                UpdateStatus(generation, s => s with
                {
                    State = wasConnected ? AnprConnectionState.Reconnecting : AnprConnectionState.ConnectionError,
                    LastError = failure.Message,
                    LastErrorAtUtc = now
                });

                var delay = NextBackoff(attempt++);
                _logger.LogInformation(
                    "ANPR connection problem ({Kind}); retrying in {Delay}.", failure.Kind, delay);

                if (!await DelayAsync(delay, token).ConfigureAwait(false))
                    break;
            }
        }
        catch (Exception ex)
        {
            // Last line of defence: a listener task must never fault, or Stop/Dispose would have to deal with it.
            await LogUnexpectedAsync(ex).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _activeListeners);
        }
    }

    private async Task ReadStreamAsync(AnprStreamConnection connection, int generation, CancellationToken token)
    {
        var framer = connection.CreateFramer(_options, captureImages: _options.MaxSnapshotBytes > 0);
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(token);

        while (true)
        {
            // Any complete part (event, heartbeat or picture) proves the camera is alive and restarts the idle timer.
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
            ProcessPart(part, generation);
        }
    }

    private void ProcessPart(AnprStreamPart part, int generation)
    {
        if (!part.IsText)
        {
            if (part.Oversized)
                Interlocked.Increment(ref _rejectedEvents);
            else if (part.Body is { Length: > 0 } && MultipartAnprFramer.IsImage(part.ContentType))
                HandleImagePart(part);
            return;
        }

        if (part.Body is null)
        {
            if (part.Oversized)
                Interlocked.Increment(ref _rejectedEvents);
            return;
        }

        var result = AnprEventParser.Parse(part.Body, part.ContentType);
        switch (result.Kind)
        {
            case AnprParseKind.Plate:
                RecordLatestEventPlate(result.Plate!);
                HandlePlate(result, generation);
                break;
            case AnprParseKind.Heartbeat:
                Interlocked.Increment(ref _heartbeatsReceived);
                break;
            case AnprParseKind.Ignored:
                Interlocked.Increment(ref _ignoredEvents);
                break;
            default:
                // NoPlate, InvalidPlate, Malformed: the stream stays up; the operator simply gets no suggestion.
                Interlocked.Increment(ref _rejectedEvents);
                break;
        }
    }

    private void HandlePlate(AnprParseResult result, int generation)
    {
        var plate = result.Plate!;
        var now = DateTime.UtcNow;

        lock (_duplicateSync)
        {
            if (string.Equals(_lastPlate, plate, StringComparison.Ordinal)
                && now - _lastPlateSeenUtc < _options.DuplicateWindow)
            {
                // Same vehicle still in view: keep the window sliding and do not touch the UI again.
                _lastPlateSeenUtc = now;
                Interlocked.Increment(ref _duplicatesSuppressed);
                return;
            }

            _lastPlate = plate;
            _lastPlateSeenUtc = now;
        }

        if (!UpdateStatus(generation, s => s with { LastPlate = plate, LastDetectedAtUtc = now }))
            return;

        Interlocked.Increment(ref _platesPublished);
        RaiseSafely(PlateDetected, new AnprPlateDetection(plate, result.RawPlate ?? plate, result.Confidence, now));
    }

    public async Task<byte[]?> TryGetOrCaptureSnapshotAsync(string? vehicleNumber, CancellationToken cancellationToken = default)
    {
        var normalizedVehicle = AnprPlateNormalizer.Normalize(vehicleNumber);
        var now = DateTime.UtcNow;

        lock (_snapshotSync)
        {
            if (_latestSnapshot is { } cached && now - cached.CapturedAtUtc <= _options.SnapshotMaxAge)
            {
                if (string.IsNullOrEmpty(normalizedVehicle)
                    || string.Equals(cached.Plate, normalizedVehicle, StringComparison.OrdinalIgnoreCase))
                {
                    return cached.ImageBytes;
                }
            }
        }

        var settings = _appliedSettings;
        if (settings is null)
        {
            var loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            settings = loaded.Settings;
        }

        if (!settings.IsEnabled)
            return null;

        var snapshotUri = AnprHttpStreamOpener.ResolveSnapshotUri(settings);
        if (snapshotUri is null)
            return null;

        return await AnprHttpStreamOpener.TryFetchSnapshotAsync(
            settings,
            snapshotUri,
            _options.MaxSnapshotBytes,
            _options.SnapshotFetchTimeout,
            cancellationToken).ConfigureAwait(false);
    }

    private void RecordLatestEventPlate(string plate)
    {
        var now = DateTime.UtcNow;
        lock (_snapshotSync)
        {
            _latestEventPlate = plate;
            _latestEventUtc = now;
            if (_latestSnapshot is not null
                && !string.Equals(_latestSnapshot.Plate, plate, StringComparison.OrdinalIgnoreCase))
            {
                _latestSnapshot = null;
            }
        }
    }

    private void HandleImagePart(AnprStreamPart part)
    {
        var now = DateTime.UtcNow;
        var disposition = part.ContentDisposition ?? string.Empty;
        var isPlateCrop = disposition.Contains("licensePlate", StringComparison.OrdinalIgnoreCase);
        var isFullFrame = !isPlateCrop;

        lock (_snapshotSync)
        {
            if (string.IsNullOrEmpty(_latestEventPlate) || now - _latestEventUtc > TimeSpan.FromSeconds(10))
                return;

            // If this event already captured a full-frame truck photo, do not overwrite it with a tiny plate crop.
            if (_latestSnapshot is { IsFullFrame: true } existing
                && string.Equals(existing.Plate, _latestEventPlate, StringComparison.OrdinalIgnoreCase)
                && now - existing.CapturedAtUtc <= TimeSpan.FromSeconds(10)
                && !isFullFrame)
            {
                return;
            }

            _latestSnapshot = new CapturedSnapshot(_latestEventPlate, part.Body!, now, isFullFrame);
        }
    }

    private sealed record CapturedSnapshot(string Plate, byte[] ImageBytes, DateTime CapturedAtUtc, bool IsFullFrame);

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

    /// <summary>Applies a status change for a listener generation. Returns false (and changes nothing) if that listener is stale.</summary>
    private bool UpdateStatus(int generation, Func<AnprServiceStatus, AnprServiceStatus> update)
    {
        AnprServiceStatus? published = null;

        lock (_statusSync)
        {
            if (generation != _activeGeneration)
                return false;

            var next = update(_status);
            if (next != _status)
            {
                _status = next;
                published = next;
            }
        }

        if (published is not null)
        {
            LogStatus(published);
            RaiseSafely(StatusChanged, published);
        }

        return true;
    }

    private void SetStatusDirect(Func<AnprServiceStatus, AnprServiceStatus> update)
    {
        AnprServiceStatus? published = null;

        lock (_statusSync)
        {
            var next = update(_status);
            if (next != _status)
            {
                _status = next;
                published = next;
            }
        }

        if (published is not null)
        {
            LogStatus(published);
            RaiseSafely(StatusChanged, published);
        }
    }

    private AnprConnectionState _lastLoggedState = AnprConnectionState.Disabled;
    private string? _lastLoggedError;

    /// <summary>Writes state changes and new errors to the local ANPR log (not heartbeats, not individual detections).</summary>
    private void LogStatus(AnprServiceStatus status)
    {
        bool errorIsNew;

        lock (_statusSync)
        {
            if (status.State == _lastLoggedState && status.LastError == _lastLoggedError)
                return;

            errorIsNew = !string.IsNullOrWhiteSpace(status.LastError) && status.LastError != _lastLoggedError;
            _lastLoggedState = status.State;
            _lastLoggedError = status.LastError;
        }

        // The error text stays in the status after a reconnect (the screen shows the last error); log it only once.
        _eventLog.Info(errorIsNew ? $"State: {status.State} - {status.LastError}" : $"State: {status.State}");
    }

    private void RaiseSafely<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null)
            return;

        // One misbehaving subscriber must not break the listener or other subscribers.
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

    private Task LogUnexpectedAsync(Exception exception)
    {
        _logger.LogError(exception, "Unexpected ANPR service error.");

        var password = _redactPassword;
        var message = exception.Message;
        if (!string.IsNullOrEmpty(password))
            message = message.Replace(password, "***", StringComparison.Ordinal);

        // Local log file only: the ANPR service has no database dependency, not even for error reporting.
        _eventLog.Error($"Unexpected error in the ANPR listener: {exception.GetType().Name}: {message}");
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
            await StopListenerAsync().ConfigureAwait(false);
            BeginNewGeneration();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        // The service provider disposes singletons synchronously. Stopping only awaits a cancelled task, so this is short.
        Task.Run(() => DisposeAsync().AsTask()).GetAwaiter().GetResult();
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
