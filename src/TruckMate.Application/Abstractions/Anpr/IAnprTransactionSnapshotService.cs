namespace TruckMate.Application.Abstractions.Anpr;

public sealed record AnprSavedSnapshots(string? FrontImagePath, string? BackImagePath)
{
    public bool HasAny => !string.IsNullOrWhiteSpace(FrontImagePath) || !string.IsNullOrWhiteSpace(BackImagePath);
}

/// <summary>
/// Captures truck snapshots from the configured ANPR cameras (Front and Back), resizes each to a compact
/// 224x224 JPEG thumbnail, and persists them to disk for inclusion in weighbridge PDFs.
/// </summary>
public interface IAnprTransactionSnapshotService
{
    Task<string?> CaptureAndSaveAsync(
        string transactionNumber,
        string vehicleNumber,
        int weighStageNumber,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<AnprSavedSnapshots> CaptureAndSaveDualAsync(
        string transactionNumber,
        string vehicleNumber,
        int weighStageNumber,
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        CaptureSingleFallbackAsync(transactionNumber, vehicleNumber, weighStageNumber, utcNow, cancellationToken);

    private async Task<AnprSavedSnapshots> CaptureSingleFallbackAsync(
        string transactionNumber,
        string vehicleNumber,
        int weighStageNumber,
        DateTime utcNow,
        CancellationToken cancellationToken) =>
        new(await CaptureAndSaveAsync(transactionNumber, vehicleNumber, weighStageNumber, utcNow, cancellationToken).ConfigureAwait(false), null);
}
