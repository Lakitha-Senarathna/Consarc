namespace TruckMate.Application.DTOs.Settings;

public sealed class CameraSettingDto
{
    public int Id { get; set; }
    public string CameraName { get; set; } = string.Empty;
    public string StreamUrl { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool CaptureOnSave { get; set; }
    public int CameraOrder { get; set; }
}

//namespace TruckMate.Application.DTOs.Settings;

//public sealed class CameraSettingDto
//{
//    public int Id { get; init; }
//    public string CameraName { get; init; } = string.Empty;
//    public string StreamUrl { get; init; } = string.Empty;
//    public bool IsActive { get; init; }
//    public bool CaptureOnSave { get; init; }
//    public int CameraOrder { get; init; }
//}