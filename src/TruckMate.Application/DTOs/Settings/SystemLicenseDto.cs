namespace TruckMate.Application.DTOs.Settings;

public sealed class SystemLicenseDto
{
    public int Id { get; init; }
    public DateTime ExpiryDateUtc { get; init; }
    public bool IsActive { get; init; }
    public bool IsExpired { get; init; }
}