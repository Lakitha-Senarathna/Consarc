using TruckMate.Application.Anpr;

namespace TruckMate.Application.Abstractions.Anpr;

public sealed record AnprDualSnapshotResult(byte[]? FrontImageBytes, byte[]? BackImageBytes);

/// <summary>
/// Provides live vehicle snapshots captured on demand from the configured ANPR cameras (Front and Back).
/// </summary>
public interface IAnprSnapshotProvider
{
    Task<byte[]?> TryGetOrCaptureSnapshotAsync(string? vehicleNumber, CancellationToken cancellationToken = default);

    Task<AnprDualSnapshotResult> TryCaptureDualSnapshotsAsync(CancellationToken cancellationToken = default) =>
        TryCaptureSingleFallbackAsync(cancellationToken);

    private async Task<AnprDualSnapshotResult> TryCaptureSingleFallbackAsync(CancellationToken cancellationToken) =>
        new(await TryGetOrCaptureSnapshotAsync(null, cancellationToken).ConfigureAwait(false), null);
}

/// <summary>
/// Optional interface for testing a single ANPR camera endpoint directly without replacing the active listener.
/// </summary>
public interface IAnprEndpointConnectionTester
{
    Task<AnprConnectionTestResult> TestEndpointConnectionAsync(
        AnprCameraEndpointSettings endpoint,
        CancellationToken cancellationToken = default);
}
