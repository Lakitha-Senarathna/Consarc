using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class CameraSetting : AuditableEntity<int>
{
    public string CameraName { get; private set; } = string.Empty;
    public string StreamUrl { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public bool CaptureOnSave { get; private set; }
    public int CameraOrder { get; private set; }

    private CameraSetting() { }

    public CameraSetting(
        string cameraName,
        string streamUrl,
        bool isActive,
        bool captureOnSave,
        int cameraOrder)
    {
        Update(cameraName, streamUrl, isActive, captureOnSave, cameraOrder);
    }

    public void Update(
        string cameraName,
        string streamUrl,
        bool isActive,
        bool captureOnSave,
        int cameraOrder)
    {
        if (string.IsNullOrWhiteSpace(cameraName))
            throw new ArgumentException("Camera name is required.", nameof(cameraName));

        if (string.IsNullOrWhiteSpace(streamUrl))
            throw new ArgumentException("Stream URL is required.", nameof(streamUrl));

        if (cameraOrder <= 0)
            throw new ArgumentOutOfRangeException(nameof(cameraOrder));

        CameraName = cameraName.Trim();
        StreamUrl = streamUrl.Trim();
        IsActive = isActive;
        CaptureOnSave = captureOnSave;
        CameraOrder = cameraOrder;
    }
}