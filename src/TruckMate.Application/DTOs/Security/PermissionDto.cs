namespace TruckMate.Application.DTOs.Security;

public sealed class PermissionDto
{
    public int Id { get; init; }
    public string PermissionCode { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
}