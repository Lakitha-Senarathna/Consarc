using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class User : AuditableEntity<int>
{
    public string Username { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public int RoleId { get; private set; }
    public bool IsActive { get; private set; }

    private User() { }

    public User(string username, string passwordHash, int roleId, bool isActive = true)
    {
        SetUsername(username);
        SetPasswordHash(passwordHash);

        if (roleId <= 0)
            throw new ArgumentOutOfRangeException(nameof(roleId));

        RoleId = roleId;
        IsActive = isActive;
    }

    public void ChangeRole(int roleId)
    {
        if (roleId <= 0)
            throw new ArgumentOutOfRangeException(nameof(roleId));

        RoleId = roleId;
    }

    public void ChangePassword(string passwordHash)
    {
        SetPasswordHash(passwordHash);
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

    private void SetUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new ArgumentException("Username is required.", nameof(username));

        Username = username.Trim().ToUpperInvariant();
    }

    private void SetPasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new ArgumentException("Password hash is required.", nameof(passwordHash));

        PasswordHash = passwordHash.Trim();
    }
}