using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.Hardware.Lights;

namespace TruckMate.Application.Features.Hardware.Services;

/// <summary>
/// Super Admin use cases for the ESP32 serial traffic light controller: load, save, connect/disconnect, port discovery,
/// and signal testing.
/// </summary>
public sealed class TrafficLightConfigurationService
{
    private static readonly SemaphoreSlim SaveGate = new(1, 1);

    private readonly ITrafficLightSettingsStore _store;
    private readonly ITrafficLightService _trafficLightService;
    private readonly IUserContext _userContext;
    private readonly IExceptionLogger _exceptionLogger;

    public TrafficLightConfigurationService(
        ITrafficLightSettingsStore store,
        ITrafficLightService trafficLightService,
        IUserContext userContext,
        IExceptionLogger exceptionLogger)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _trafficLightService = trafficLightService ?? throw new ArgumentNullException(nameof(trafficLightService));
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));
    }

    public TrafficLightStatus GetStatus() => _trafficLightService.Status;

    public IReadOnlyList<string> GetAvailablePorts() => _trafficLightService.GetAvailablePorts();

    public async Task<Result<TrafficLightConfigurationDto>> GetConfigurationAsync(CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<TrafficLightConfigurationDto>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        try
        {
            var loaded = await _store.LoadAsync(cancellationToken);
            return Result<TrafficLightConfigurationDto>.Success(new TrafficLightConfigurationDto(
                loaded.Settings.IsEnabled,
                loaded.Settings.PortName,
                loaded.Settings.BaudRate,
                loaded.Problem));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(ex, "Traffic light settings load failed", nameof(GetConfigurationAsync), cancellationToken);
            return Result<TrafficLightConfigurationDto>.Failure("Traffic light settings could not be loaded. The error was logged.");
        }
    }

    public async Task<Result<TrafficLightStatus>> SaveAsync(
        TrafficLightConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<TrafficLightStatus>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        var portName = (request.PortName ?? string.Empty).Trim();
        if (request.IsEnabled && string.IsNullOrWhiteSpace(portName))
            return Result<TrafficLightStatus>.Failure("Please select or enter a serial port when the traffic light is enabled.");

        if (request.BaudRate <= 0)
            return Result<TrafficLightStatus>.Failure("Baud rate must be greater than zero.");

        var candidate = new TrafficLightSettings(request.IsEnabled, portName, request.BaudRate);

        await SaveGate.WaitAsync(cancellationToken);
        try
        {
            await _store.SaveAsync(candidate, cancellationToken);
            await _trafficLightService.ApplyConfigurationAsync(candidate, cancellationToken);
            return Result<TrafficLightStatus>.Success(_trafficLightService.Status);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(ex, "Traffic light settings save failed", nameof(SaveAsync), cancellationToken);
            return Result<TrafficLightStatus>.Failure("Traffic light settings could not be saved. The error was logged.");
        }
        finally
        {
            SaveGate.Release();
        }
    }

    public async Task<Result<TrafficLightCommandResult>> ConnectAsync(
        string portName,
        int baudRate = TrafficLightSettings.DefaultBaudRate,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<TrafficLightCommandResult>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        if (string.IsNullOrWhiteSpace(portName))
            return Result<TrafficLightCommandResult>.Failure("Please select or enter a serial port.");

        if (baudRate <= 0)
            return Result<TrafficLightCommandResult>.Failure("Baud rate must be greater than zero.");

        var result = await _trafficLightService.ConnectAsync(portName.Trim(), baudRate, cancellationToken);
        return result.Success
            ? Result<TrafficLightCommandResult>.Success(result)
            : Result<TrafficLightCommandResult>.Failure(result.Message);
    }

    public async Task<Result> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        await _trafficLightService.DisconnectAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<TrafficLightCommandResult>> TestSignalAsync(
        TrafficLightSignalState state,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<TrafficLightCommandResult>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        var result = await _trafficLightService.SendSignalAsync(state, cancellationToken);
        return result.Success
            ? Result<TrafficLightCommandResult>.Success(result)
            : Result<TrafficLightCommandResult>.Failure(result.Message);
    }

    private async Task LogSafelyAsync(Exception ex, string title, string methodName, CancellationToken cancellationToken)
    {
        try
        {
            await _exceptionLogger.LogAsync(
                ex,
                title,
                nameof(TrafficLightConfigurationService),
                new ExceptionLogContext { MethodName = methodName },
                cancellationToken);
        }
        catch
        {
            // Logging failures must not mask the user-facing error.
        }
    }
}
