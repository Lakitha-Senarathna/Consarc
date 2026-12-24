using TruckMate.Application.Anpr;

namespace TruckMate.Application.Abstractions.Anpr;

/// <summary>
/// Single managed connection to the configured ANPR camera. All members are safe to call from any thread and none
/// of them blocks on the camera: the listener runs on its own background task.
/// </summary>
public interface IAnprCameraService
{
    /// <summary>Latest service state. Cheap, lock-protected snapshot.</summary>
    AnprServiceStatus Status { get; }

    /// <summary>
    /// Raised on a background thread for each new vehicle registration (duplicates are suppressed). Subscribers must
    /// be non-blocking and marshal to the UI thread themselves.
    /// </summary>
    event EventHandler<AnprPlateDetection>? PlateDetected;

    /// <summary>Raised on a background thread when <see cref="Status"/> changes.</summary>
    event EventHandler<AnprServiceStatus>? StatusChanged;

    /// <summary>Loads the persisted settings and applies them. Used once after application start-up.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops the current listener (if any) and, when the settings are enabled, starts exactly one new listener.
    /// Calls are serialised, so two listeners can never run at the same time.
    /// </summary>
    Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Cancels the listener and releases its connection. Retains the saved configuration.</summary>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// One-shot connection and authentication check with a finite timeout. Opens a temporary connection that is
    /// always disposed, and never touches the running listener.
    /// </summary>
    Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default);
}
