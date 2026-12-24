namespace TruckMate.Application.Abstractions.Hardware;

public interface ICameraService
{
    Task<IReadOnlyCollection<string>> CaptureSnapshotsAsync(
        string transactionNumber,
        int weighStage,
        CancellationToken cancellationToken = default);
}