using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class Transporter : AuditableEntity<int>
{
    public string Name { get; private set; } = string.Empty;
    public string NormalizedName { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }

    private Transporter() { }

    public Transporter(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Transporter name is required.", nameof(name));

        Name = name.Trim();
        NormalizedName = NormalizeName(name);
        IsActive = true;
    }

    public void Update(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Transporter name is required.", nameof(name));

        Name = name.Trim();
        NormalizedName = NormalizeName(name);
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

    private static string NormalizeName(string name)
    {
        return name.Trim().ToUpperInvariant();
    }
}
