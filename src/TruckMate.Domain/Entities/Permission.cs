using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class Permission : AuditableEntity<int>
{
    public string PermissionCode { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;

    private Permission() { }

    public Permission(string permissionCode, string displayName)
    {
        if (string.IsNullOrWhiteSpace(permissionCode))
            throw new ArgumentException("Permission code is required.", nameof(permissionCode));

        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Display name is required.", nameof(displayName));

        PermissionCode = permissionCode.Trim().ToUpperInvariant();
        DisplayName = displayName.Trim();
    }
}