using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;

namespace TruckMate.Presentation.Tests;

/// <summary>An ANPR service whose events are raised on a thread-pool thread, like the real listener.</summary>
internal sealed class FakeAnprCamera : IAnprCameraService
{
    private EventHandler<AnprPlateDetection>? _plateDetected;
    private EventHandler<AnprServiceStatus>? _statusChanged;

    public AnprServiceStatus Status { get; private set; } = AnprServiceStatus.Initial;
    public List<AnprCameraSettings> Applied { get; } = new();
    public List<AnprCameraSettings> Tested { get; } = new();
    public AnprConnectionTestResult TestResult { get; set; } = new(AnprTestOutcome.Success, "Connected to the camera.");

    public int PlateSubscriberCount => _plateDetected?.GetInvocationList().Length ?? 0;
    public int StatusSubscriberCount => _statusChanged?.GetInvocationList().Length ?? 0;

    public event EventHandler<AnprPlateDetection>? PlateDetected
    {
        add => _plateDetected += value;
        remove => _plateDetected -= value;
    }

    public event EventHandler<AnprServiceStatus>? StatusChanged
    {
        add => _statusChanged += value;
        remove => _statusChanged -= value;
    }

    /// <summary>Raises a detection from a background thread and waits until the handlers returned.</summary>
    public Task RaisePlateAsync(string plate) => Task.Run(() =>
        _plateDetected?.Invoke(this, new AnprPlateDetection(plate, plate, 95, DateTime.UtcNow)));

    public Task SetStatusAsync(AnprServiceStatus status) => Task.Run(() =>
    {
        Status = status;
        _statusChanged?.Invoke(this, status);
    });

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
    {
        Applied.Add(settings);
        return Task.CompletedTask;
    }

    public Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
    {
        Tested.Add(settings);
        return Task.FromResult(TestResult);
    }
}

internal sealed class FakeUserContext : IUserContext
{
    private CurrentUser _user;

    public FakeUserContext(int roleId = AccessPolicy.SuperAdminRoleId)
    {
        _user = new CurrentUser { UserId = 1, Username = "test", RoleId = roleId, IsAuthenticated = true };
    }

    public CurrentUser GetCurrentUser() => _user;
    public void SetCurrentUser(CurrentUser user) => _user = user;
    public void Clear() => _user = CurrentUser.Anonymous;
}

internal sealed class FakeExceptionLogger : IExceptionLogger
{
    public List<Exception> Logged { get; } = new();

    public Task LogAsync(Exception exception, string title, string? source = null, CancellationToken cancellationToken = default)
    {
        Logged.Add(exception);
        return Task.CompletedTask;
    }

    public Task LogAsync(Exception exception, string title, string? source, ExceptionLogContext context, CancellationToken cancellationToken = default)
    {
        Logged.Add(exception);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryAnprStore : IAnprSettingsStore
{
    public AnprSettingsLoadResult Stored { get; set; } = AnprSettingsLoadResult.Default;
    public int SaveCalls { get; private set; }

    public Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Stored);

    public Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        Stored = new AnprSettingsLoadResult(settings, null);
        return Task.CompletedTask;
    }
}

internal sealed class FakeAnprEventLog : IAnprEventLog
{
    public List<string> Errors { get; } = new();

    public void Info(string message)
    {
    }

    public void Error(string message, Exception? exception = null) => Errors.Add(message);
}
