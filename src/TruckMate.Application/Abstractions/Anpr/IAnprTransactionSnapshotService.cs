namespace TruckMate.Application.Abstractions.Anpr;

/// <summary>
/// Captures a truck snapshot from the ANPR camera, resizes it to a compact thumbnail (224x224), and persists it to disk
/// for inclusion in weighbridge PDF reports.
/// </summary>
public interface IAnprTransactionSnapshotService
{
    Task<string?> CaptureAndSaveAsync(
        string transactionNumber,
        string vehicleNumber,
        int weighStageNumber,
        DateTime utcNow,
        CancellationToken cancellationToken = default);
}
