namespace TruckMate.Application.DTOs.Settings;

public sealed class MobileAppSettingsDto
{
    public bool MobileAppEnabled { get; set; }
    public string? CompanyName { get; set; }
    public string? CompanyAccessId { get; set; }
    public string? CompanySyncKey { get; set; } // show once, then store encrypted locally
    public string? SupabaseUrl { get; set; }
    public string? SupabaseAnonKey { get; set; }
}