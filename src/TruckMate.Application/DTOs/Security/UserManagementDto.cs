namespace TruckMate.Application.DTOs.Security;

public sealed class UserManagementDto
{
    public int Id { get; init; }
    public string Username { get; init; } = string.Empty;
    public int RoleId { get; init; }
    public string RoleName { get; init; } = string.Empty;
    public bool IsActive { get; init; }
}