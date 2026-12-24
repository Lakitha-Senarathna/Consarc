using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class Role : AuditableEntity<int>
{
    private readonly List<RolePermission> _rolePermissions = new();

    public string RoleName { get; private set; } = string.Empty;

    public IReadOnlyCollection<RolePermission> RolePermissions => _rolePermissions.AsReadOnly();

    private Role() { }

    public Role(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
            throw new ArgumentException("Role name is required.", nameof(roleName));

        RoleName = roleName.Trim();
    }

    public Role(int id, string roleName)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id));

        if (string.IsNullOrWhiteSpace(roleName))
            throw new ArgumentException("Role name is required.", nameof(roleName));

        Id = id;
        RoleName = roleName.Trim();
    }

    public void Rename(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
            throw new ArgumentException("Role name is required.", nameof(roleName));

        RoleName = roleName.Trim();
    }

    public void AddPermission(int permissionId)
    {
        if (permissionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(permissionId));

        if (_rolePermissions.Any(x => x.PermissionId == permissionId))
            return;

        _rolePermissions.Add(new RolePermission(Id, permissionId));
    }

    public void RemovePermission(int permissionId)
    {
        var existing = _rolePermissions.FirstOrDefault(x => x.PermissionId == permissionId);
        if (existing is not null)
        {
            _rolePermissions.Remove(existing);
        }
    }
}