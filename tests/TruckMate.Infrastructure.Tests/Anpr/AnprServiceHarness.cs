using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

internal sealed class FakeSettingsStore : IAnprSettingsStore
{
    public AnprSettingsLoadResult Stored { get; set; } = AnprSettingsLoadResult.Default;
    public TimeSpan LoadDelay { get; set; } = TimeSpan.Zero;
    public int LoadCalls;
    public int SaveCalls;

    public async Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref LoadCalls);
        if (LoadDelay > TimeSpan.Zero)
            await Task.Delay(LoadDelay, cancellationToken);

        return Stored;
    }

    public Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref SaveCalls);
        Stored = new AnprSettingsLoadResult(settings, null);
        return Task.CompletedTask;
    }
}

/// <summary>Collects every log line (message and exception text) so tests can prove nothing sensitive is logged.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Lines.Enqueue(formatter(state, exception) + (exception is null ? string.Empty : " | " + exception));
    }
}

internal sealed class RecordingAnprEventLog : TruckMate.Application.Abstractions.Anpr.IAnprEventLog
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public void Info(string message) => Lines.Enqueue(message);

    public void Error(string message, Exception? exception = null) =>
        Lines.Enqueue("ERROR " + message + (exception is null ? string.Empty : " | " + exception.GetType().Name + ": " + exception.Message));
}

/// <summary>An <see cref="AnprCameraService"/> wired to in-memory fakes with test-speed timings, plus event recorders.</summary>
internal sealed class AnprServiceHarness : IAsyncDisposable
{
    public AnprServiceHarness(AnprServiceOptions? options = null)
    {
        Store = new FakeSettingsStore();
        Logger = new CapturingLogger<AnprCameraService>();
        EventLog = new RecordingAnprEventLog();
        Service = new AnprCameraService(Store, options ?? FastOptions(), Logger, EventLog);
        Service.PlateDetected += (_, detection) => Plates.Enqueue(detection);
        Service.StatusChanged += (_, status) => Statuses.Enqueue(status);
    }

    public FakeSettingsStore Store { get; }
    public CapturingLogger<AnprCameraService> Logger { get; }
    public RecordingAnprEventLog EventLog { get; }
    public AnprCameraService Service { get; }
    public ConcurrentQueue<AnprPlateDetection> Plates { get; } = new();
    public ConcurrentQueue<AnprServiceStatus> Statuses { get; } = new();

    public static AnprServiceOptions FastOptions(
        TimeSpan? idle = null,
        TimeSpan? duplicateWindow = null,
        TimeSpan? connectTimeout = null,
        TimeSpan? testTimeout = null,
        int maxAuthFailures = 3) => new()
    {
        ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(3),
        TestTimeout = testTimeout ?? TimeSpan.FromSeconds(3),
        IdleTimeout = idle ?? TimeSpan.FromSeconds(30),
        ReconnectDelays = new[] { TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(120) },
        JitterFraction = 0,
        MaxJitter = TimeSpan.Zero,
        StableConnectionThreshold = TimeSpan.FromMilliseconds(500),
        AuthFailureRetryDelay = TimeSpan.FromMilliseconds(150),
        MaxAuthFailures = maxAuthFailures,
        DuplicateWindow = duplicateWindow ?? TimeSpan.FromSeconds(30),
        MaxEventBytes = 64 * 1024,
        StopTimeout = TimeSpan.FromSeconds(5)
    };

    public static AnprCameraSettings Config(
        FakeCameraServer server,
        string password = "secret",
        bool enabled = true,
        AnprAuthenticationMode mode = AnprAuthenticationMode.Digest,
        string user = "admin",
        string? snapshotUrl = null) =>
        new(
            enabled,
            server.Url.ToString(),
            user,
            password,
            mode,
            snapshotUrl: snapshotUrl ?? $"http://127.0.0.1:{server.Port}/ISAPI/Streaming/channels/101/picture");

    public static async Task<bool> EventuallyAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;

            await Task.Delay(10);
        }

        return condition();
    }

    public Task<bool> WaitForStateAsync(AnprConnectionState state, int timeoutMs = 5000) =>
        EventuallyAsync(() => Service.Status.State == state, timeoutMs);

    public Task<bool> WaitForPlatesAsync(int count, int timeoutMs = 5000) =>
        EventuallyAsync(() => Plates.Count >= count, timeoutMs);

    public string AllLogText => string.Join("\n", Logger.Lines);

    public ValueTask DisposeAsync() => Service.DisposeAsync();
}
