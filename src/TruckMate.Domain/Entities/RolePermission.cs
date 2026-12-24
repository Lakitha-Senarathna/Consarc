namespace TruckMate.Domain.Entities;

public sealed class RolePermission
{
    public int RoleId { get; private set; }
    public int PermissionId { get; private set; }

    private RolePermission() { }

    public RolePermission(int roleId, int permissionId)
    {
        if (roleId <= 0)
            throw new ArgumentOutOfRangeException(nameof(roleId));

        if (permissionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(permissionId));

        RoleId = roleId;
        PermissionId = permissionId;
    }
}