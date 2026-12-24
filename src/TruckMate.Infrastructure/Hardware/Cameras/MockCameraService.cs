using TruckMate.Application.Abstractions.Hardware;

namespace TruckMate.Infrastructure.Hardware.Cameras;

public sealed class MockCameraService : ICameraService
{
    public Task<IReadOnlyCollection<string>> CaptureSnapshotsAsync(
        string transactionNumber,
        int weighStage,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyCollection<string> paths = Array.Empty<string>();
        return Task.FromResult(paths);
    }
}