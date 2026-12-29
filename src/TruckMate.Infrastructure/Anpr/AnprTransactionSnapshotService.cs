using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

public interface IAnprImageResizer
{
    byte[] ResizeToSquareJpeg(byte[] imageBytes, int size = AnprSnapshotDimensions.TargetWidth);
}

/// <summary>
/// Resizes camera snapshots onto a compact 224x224 JPEG canvas on Windows using <see cref="System.Drawing"/>.
/// </summary>
public sealed class SystemDrawingAnprImageResizer : IAnprImageResizer
{
    private const long JpegQuality = 80L;

    public byte[] ResizeToSquareJpeg(byte[] imageBytes, int size = AnprSnapshotDimensions.TargetWidth)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size));

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("System.Drawing image resizing is only supported on Windows.");

        return ResizeWindows(imageBytes, size);
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ResizeWindows(byte[] imageBytes, int size)
    {
        using var input = new MemoryStream(imageBytes, writable: false);
        using var source = Image.FromStream(input, useEmbeddedColorManagement: true, validateImageData: true);
        using var target = new Bitmap(size, size, PixelFormat.Format24bppRgb);

        target.SetResolution(96f, 96f);

        using (var graphics = Graphics.FromImage(target))
        {
            graphics.Clear(Color.White);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var scale = Math.Min((float)size / source.Width, (float)size / source.Height);
            var drawWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
            var drawHeight = Math.Max(1, (int)Math.Round(source.Height * scale));
            var offsetX = (size - drawWidth) / 2;
            var offsetY = (size - drawHeight) / 2;

            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(
                source,
                new Rectangle(offsetX, offsetY, drawWidth, drawHeight),
                0,
                0,
                source.Width,
                source.Height,
                GraphicsUnit.Pixel,
                attributes);
        }

        using var output = new MemoryStream();
        var jpegEncoder = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
        if (jpegEncoder is not null)
        {
            using var encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, JpegQuality);
            target.Save(output, jpegEncoder, encoderParams);
        }
        else
        {
            target.Save(output, ImageFormat.Jpeg);
        }

        return output.ToArray();
    }
}

/// <summary>
/// Captures the latest ANPR truck photo (or fetches it from the camera snapshot URL), resizes it to 224x224 JPEG, and
/// saves it atomically under <c>Snapshots/yyyy/MM/</c>. Never throws when ANPR is disabled or unreachable.
/// </summary>
public sealed class AnprTransactionSnapshotService : IAnprTransactionSnapshotService
{
    private readonly IAnprSnapshotProvider _snapshotProvider;
    private readonly IAnprImageResizer _imageResizer;
    private readonly string _snapshotsRootDirectory;
    private readonly ILogger<AnprTransactionSnapshotService> _logger;

    public AnprTransactionSnapshotService(
        IAnprSnapshotProvider snapshotProvider,
        IAnprImageResizer imageResizer,
        string snapshotsRootDirectory,
        ILogger<AnprTransactionSnapshotService>? logger = null)
    {
        _snapshotProvider = snapshotProvider ?? throw new ArgumentNullException(nameof(snapshotProvider));
        _imageResizer = imageResizer ?? throw new ArgumentNullException(nameof(imageResizer));
        if (string.IsNullOrWhiteSpace(snapshotsRootDirectory))
            throw new ArgumentException("Snapshots root directory is required.", nameof(snapshotsRootDirectory));

        _snapshotsRootDirectory = snapshotsRootDirectory;
        _logger = logger ?? NullLogger<AnprTransactionSnapshotService>.Instance;
    }

    public async Task<string?> CaptureAndSaveAsync(
        string transactionNumber,
        string vehicleNumber,
        int weighStageNumber,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var saved = await CaptureAndSaveDualAsync(transactionNumber, vehicleNumber, weighStageNumber, utcNow, cancellationToken)
            .ConfigureAwait(false);
        return saved.FrontImagePath ?? saved.BackImagePath;
    }

    public async Task<AnprSavedSnapshots> CaptureAndSaveDualAsync(
        string transactionNumber,
        string vehicleNumber,
        int weighStageNumber,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transactionNumber))
            return new AnprSavedSnapshots(null, null);

        try
        {
            var captured = await _snapshotProvider
                .TryCaptureDualSnapshotsAsync(cancellationToken)
                .ConfigureAwait(false);

            var frontPath = await ResizeAndWriteAsync(
                captured.FrontImageBytes,
                transactionNumber,
                weighStageNumber,
                "front",
                utcNow,
                cancellationToken).ConfigureAwait(false);

            var backPath = await ResizeAndWriteAsync(
                captured.BackImageBytes,
                transactionNumber,
                weighStageNumber,
                "back",
                utcNow,
                cancellationToken).ConfigureAwait(false);

            return new AnprSavedSnapshots(frontPath, backPath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ANPR snapshot capture failed for transaction {TransactionNumber}.", transactionNumber);
            return new AnprSavedSnapshots(null, null);
        }
    }

    private async Task<string?> ResizeAndWriteAsync(
        byte[]? rawBytes,
        string transactionNumber,
        int weighStageNumber,
        string cameraRole,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (rawBytes is null || rawBytes.Length == 0)
            return null;

        try
        {
            var resizedBytes = _imageResizer.ResizeToSquareJpeg(rawBytes, AnprSnapshotDimensions.TargetWidth);
            if (resizedBytes.Length == 0)
                return null;

            var targetPath = BuildSnapshotPath(transactionNumber, weighStageNumber, cameraRole, utcNow);
            var directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, resizedBytes, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }

            return targetPath;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ANPR {CameraRole} snapshot save failed for transaction {TransactionNumber}.", cameraRole, transactionNumber);
            return null;
        }
    }

    internal string BuildSnapshotPath(string transactionNumber, int weighStageNumber, DateTime utcNow) =>
        BuildSnapshotPath(transactionNumber, weighStageNumber, "anpr", utcNow);

    internal string BuildSnapshotPath(string transactionNumber, int weighStageNumber, string cameraRole, DateTime utcNow)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(transactionNumber.Trim().Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(sanitized))
            sanitized = "tx";

        var suffix = string.Equals(cameraRole, "anpr", StringComparison.OrdinalIgnoreCase)
            ? $"{sanitized}_s{weighStageNumber}_anpr.jpg"
            : $"{sanitized}_s{weighStageNumber}_{cameraRole}_anpr.jpg";

        return Path.Combine(
            _snapshotsRootDirectory,
            utcNow.ToString("yyyy"),
            utcNow.ToString("MM"),
            suffix);
    }
}
