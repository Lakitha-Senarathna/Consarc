using TruckMate.Application.Anpr;

namespace TruckMate.Application.Abstractions.Anpr;

/// <summary>
/// Result of loading the stored ANPR settings. <see cref="Problem"/> is a friendly message when stored data existed
/// but could not be used (for example the protected password cannot be read on this machine).
/// </summary>
public sealed record AnprSettingsLoadResult(AnprCameraSettings Settings, string? Problem)
{
    public static AnprSettingsLoadResult Default { get; } = new(AnprCameraSettings.Disabled, null);
}

/// <summary>
/// Persistence of the ANPR camera settings. ANPR settings belong to one weighbridge station (the camera is attached
/// to a station) and the password is protected with the machine-bound secret protector, so they are kept in a local
/// protected file rather than in the shared SQL Server database.
/// </summary>
public interface IAnprSettingsStore
{
    /// <summary>Never returns null: when nothing is stored the result is the disabled default.</summary>
    Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default);
}
