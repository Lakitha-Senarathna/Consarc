namespace TruckMate.Application.Abstractions.Anpr;

/// <summary>
/// Provides the latest vehicle snapshot captured from the ANPR camera stream or fetched from the camera's HTTP
/// snapshot endpoint.
/// </summary>
public interface IAnprSnapshotProvider
{
    Task<byte[]?> TryGetOrCaptureSnapshotAsync(string? vehicleNumber, CancellationToken cancellationToken = default);
}
