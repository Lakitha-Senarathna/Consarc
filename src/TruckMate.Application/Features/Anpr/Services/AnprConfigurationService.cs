using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;

namespace TruckMate.Application.Features.Anpr.Services;

/// <summary>
/// Use cases behind the ANPR Camera settings screen: load, save (persist then restart the listener) and test the
/// connection. Changing or testing the camera configuration is restricted to Super Admin, matching the other hardware
/// settings. The stale-plate protection duration alone may also be read and changed by Admin.
/// </summary>
public sealed class AnprConfigurationService
{
    // Scoped service, so serialise concurrent saves process-wide: persist + apply must be one atomic step.
    private static readonly SemaphoreSlim SaveGate = new(1, 1);

    private readonly IAnprSettingsStore _store;
    private readonly IAnprCameraService _cameraService;
    private readonly IUserContext _userContext;
    private readonly IAnprEventLog _eventLog;

    public AnprConfigurationService(
        IAnprSettingsStore store,
        IAnprCameraService cameraService,
        IUserContext userContext,
        IAnprEventLog eventLog)
    {
        _store = store;
        _cameraService = cameraService;
        _userContext = userContext;
        _eventLog = eventLog;
    }

    public AnprServiceStatus GetStatus() => _cameraService.Status;

    public async Task<Result<AnprConfigurationDto>> GetConfigurationAsync(CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<AnprConfigurationDto>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        try
        {
            var loaded = await _store.LoadAsync(cancellationToken);
            var settings = loaded.Settings;

            var back = settings.BackCamera;
            return Result<AnprConfigurationDto>.Success(new AnprConfigurationDto(
                settings.IsEnabled,
                settings.CameraApiUrl,
                settings.Username,
                settings.HasPassword,
                settings.AuthenticationMode,
                loaded.Problem,
                settings.StalePlateProtectionSeconds,
                settings.SnapshotUrl,
                new AnprEndpointConfigurationDto(
                    back.IsEnabled,
                    back.CameraApiUrl,
                    back.SnapshotUrl,
                    back.Username,
                    back.HasPassword,
                    back.AuthenticationMode)));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogAsync(ex, "ANPR settings load failed", nameof(GetConfigurationAsync));
            return Result<AnprConfigurationDto>.Failure("ANPR camera settings could not be loaded. The error was logged.");
        }
    }

    public async Task<Result> SaveAsync(AnprConfigurationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        await SaveGate.WaitAsync(cancellationToken);
        try
        {
            var settingsResult = await BuildSettingsAsync(request, cancellationToken);
            var candidate = settingsResult.Settings;

            var validation = AnprSettingsValidator.Validate(candidate, requireComplete: candidate.IsEnabled);
            if (!validation.IsValid)
                return Result.Failure(validation.ErrorText);

            try
            {
                await _store.SaveAsync(candidate, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (AnprSettingsAccessException ex)
            {
                // Secure access policy could not be established: nothing was written and no access was widened.
                await LogAsync(ex, "ANPR settings not saved: access policy error", nameof(SaveAsync));
                return Result.Failure(ex.Message);
            }
            catch (Exception ex)
            {
                await LogAsync(ex, "ANPR settings save failed", nameof(SaveAsync));
                return Result.Failure(
                    "ANPR camera settings could not be saved. Check that the TruckMate Config folder is writable. The error was logged.");
            }

            try
            {
                await _cameraService.ApplyConfigurationAsync(candidate, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                await LogAsync(ex, "ANPR listener restart failed", nameof(SaveAsync));
                return Result.Failure(
                    "The settings were saved, but the ANPR service could not be restarted. Restart TruckMate or save again. The error was logged.");
            }

            return validation.Warnings.Count == 0
                ? Result.Success()
                : Result.Success(validation.Warnings.ToArray());
        }
        finally
        {
            SaveGate.Release();
        }
    }

    /// <summary>Current stale-plate protection duration in seconds. Admin or Super Admin; contains nothing secret.</summary>
    public async Task<Result<int>> GetStalePlateProtectionSecondsAsync(CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return Result<int>.Failure(access.Error ?? AccessPolicy.AdminOrSuperAdminMessage);

        try
        {
            var loaded = await _store.LoadAsync(cancellationToken);
            return Result<int>.Success(loaded.Settings.StalePlateProtectionSeconds);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogAsync(ex, "ANPR stale plate setting load failed", nameof(GetStalePlateProtectionSecondsAsync));
            return Result<int>.Failure("The stale plate protection setting could not be loaded. The error was logged.");
        }
    }

    /// <summary>
    /// Changes only the stale-plate protection duration (15 to 600 seconds). Admin or Super Admin. Everything else in the
    /// stored configuration, including the credentials, is carried over untouched, and the camera connection is not restarted:
    /// the new value takes effect on the screens immediately.
    /// </summary>
    public async Task<Result> SaveStalePlateProtectionSecondsAsync(int seconds, CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        var rangeError = AnprSettingsValidator.ValidateStalePlateProtection(seconds);
        if (rangeError is not null)
            return Result.Failure(rangeError);

        await SaveGate.WaitAsync(cancellationToken);
        try
        {
            var loaded = await _store.LoadAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(loaded.Problem))
            {
                // Saving now would write back incomplete settings (for example without the credentials that cannot be read).
                return Result.Failure(
                    "The stored ANPR camera settings have a problem, so this setting was not changed: " + loaded.Problem +
                    " A Super Admin must correct the ANPR camera settings first.");
            }

            var updated = loaded.Settings.WithStalePlateProtectionSeconds(seconds);

            try
            {
                await _store.SaveAsync(updated, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (AnprSettingsAccessException ex)
            {
                await LogAsync(ex, "ANPR stale plate setting not saved: access policy error", nameof(SaveStalePlateProtectionSecondsAsync));
                return Result.Failure(ex.Message);
            }
            catch (Exception ex)
            {
                await LogAsync(ex, "ANPR stale plate setting save failed", nameof(SaveStalePlateProtectionSecondsAsync));
                return Result.Failure(
                    "The setting could not be saved. Check that the TruckMate Config folder is writable. The error was logged.");
            }

            try
            {
                // Same connection settings, so the running listener is kept and only the duration is updated.
                await _cameraService.ApplyConfigurationAsync(updated, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                await LogAsync(ex, "ANPR stale plate setting apply failed", nameof(SaveStalePlateProtectionSecondsAsync));
                return Result.Failure(
                    "The setting was saved, but could not be applied to the running service. Restart TruckMate to apply it. The error was logged.");
            }

            return Result.Success();
        }
        finally
        {
            SaveGate.Release();
        }
    }

    public async Task<Result<AnprConnectionTestResult>> TestConnectionAsync(
        AnprConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<AnprConnectionTestResult>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        try
        {
            var settingsResult = await BuildSettingsAsync(request, cancellationToken);
            var candidate = settingsResult.Settings;

            var validation = AnprSettingsValidator.ValidateEndpoint(candidate.FrontEndpoint, requireComplete: true);
            if (!validation.IsValid)
            {
                return Result<AnprConnectionTestResult>.Success(
                    new AnprConnectionTestResult(AnprTestOutcome.InvalidConfiguration, validation.ErrorText));
            }

            var result = await _cameraService.TestConnectionAsync(candidate, cancellationToken);
            return Result<AnprConnectionTestResult>.Success(result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogAsync(ex, "ANPR connection test failed", nameof(TestConnectionAsync));
            return Result<AnprConnectionTestResult>.Failure("The connection test failed unexpectedly. The error was logged.");
        }
    }

    public async Task<Result<AnprConnectionTestResult>> TestBackConnectionAsync(
        AnprConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return Result<AnprConnectionTestResult>.Failure(access.Error ?? AccessPolicy.SuperAdminOnlyMessage);

        try
        {
            var settingsResult = await BuildSettingsAsync(request, cancellationToken);
            var back = settingsResult.Settings.BackCamera;

            var validation = AnprSettingsValidator.ValidateEndpoint(back, requireComplete: true);
            if (!validation.IsValid)
            {
                return Result<AnprConnectionTestResult>.Success(
                    new AnprConnectionTestResult(AnprTestOutcome.InvalidConfiguration, validation.ErrorText));
            }

            var result = _cameraService is IAnprEndpointConnectionTester tester
                ? await tester.TestEndpointConnectionAsync(back, cancellationToken)
                : await _cameraService.TestConnectionAsync(
                    back.ToSingleCameraSettings(settingsResult.Settings.StalePlateProtectionSeconds),
                    cancellationToken);

            return Result<AnprConnectionTestResult>.Success(result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogAsync(ex, "ANPR back camera connection test failed", nameof(TestBackConnectionAsync));
            return Result<AnprConnectionTestResult>.Failure("The connection test failed unexpectedly. The error was logged.");
        }
    }

    private async Task<(AnprCameraSettings Settings, string? Problem)> BuildSettingsAsync(
        AnprConfigurationRequest request,
        CancellationToken cancellationToken)
    {
        var password = request.NewPassword;
        var backRequest = request.BackCamera;
        var backPassword = backRequest?.NewPassword;
        string? problem = null;

        AnprCameraSettings? storedSettings = null;
        if (string.IsNullOrEmpty(password) || (backRequest is not null && string.IsNullOrEmpty(backPassword)))
        {
            var stored = await _store.LoadAsync(cancellationToken);
            storedSettings = stored.Settings;
            problem = stored.Problem;
        }

        if (string.IsNullOrEmpty(password))
            password = storedSettings?.Password;

        AnprCameraEndpointSettings? backCamera = null;
        if (backRequest is not null)
        {
            if (string.IsNullOrEmpty(backPassword))
                backPassword = storedSettings?.BackCamera.Password;

            backCamera = new AnprCameraEndpointSettings(
                backRequest.IsEnabled,
                backRequest.CameraApiUrl,
                backRequest.Username,
                backPassword,
                backRequest.AuthenticationMode,
                backRequest.SnapshotUrl);
        }
        else if (storedSettings is not null)
        {
            backCamera = storedSettings.BackCamera;
        }

        var settings = new AnprCameraSettings(
            request.IsEnabled,
            request.CameraApiUrl,
            request.Username,
            password,
            request.AuthenticationMode,
            request.StalePlateProtectionSeconds,
            request.SnapshotUrl,
            backCamera);

        return (settings, problem);
    }

    private Task LogAsync(Exception exception, string title, string source)
    {
        // Local ANPR log file: reporting a settings problem must not depend on the database.
        _eventLog.Error($"{title} ({source})", exception);
        return Task.CompletedTask;
    }
}
