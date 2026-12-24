namespace TruckMate.Application.DTOs.Settings;

public sealed class LicenseStatusDto
{
    public bool IsActivated { get; set; }
    public bool IsExpired { get; set; }
    public bool IsMachineMatched { get; set; }

    public string CurrentMachineUuid { get; set; } = string.Empty;
    public string? AuthorizedMachineUuid { get; set; }

    public DateTime? InstalledDateUtc { get; set; }
    public int? DurationMonths { get; set; }
    public DateTime? ExpiryDateUtc { get; set; }
}