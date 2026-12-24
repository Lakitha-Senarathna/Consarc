namespace TruckMate.Application.Common;

public sealed class SuperAdminSettings
{
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public int MaxFailedAttempts { get; set; } = 3;
    public int LockoutHours { get; set; } = 24;
}