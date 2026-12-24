using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class Driver : AuditableEntity<int>
{
    public string Name { get; private set; } = string.Empty;
    public string? ContactNumber { get; private set; }
    public bool IsActive { get; private set; }

    private Driver() { }

    public Driver(string name, string? contactNumber)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Driver name is required.", nameof(name));

        Name = name.Trim();
        ContactNumber = string.IsNullOrWhiteSpace(contactNumber) ? null : contactNumber.Trim();
        IsActive = true;
    }

    public void Update(string name, string? contactNumber)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Driver name is required.", nameof(name));

        Name = name.Trim();
        ContactNumber = string.IsNullOrWhiteSpace(contactNumber) ? null : contactNumber.Trim();
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;
}