namespace TruckMate.Application.DTOs.Settings;

public sealed class LicenseActivationDto
{
    public string LicenseKey { get; set; } = string.Empty;
    public DateTime InstalledDateUtc { get; set; }
    public int DurationMonths { get; set; }
    public string AuthorizedMachineUuid { get; set; } = string.Empty;
}