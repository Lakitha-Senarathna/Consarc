using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class Bag : AuditableEntity<int>
{
    private const int CodeMaxLength = 50;

    public string Code { get; private set; } = string.Empty;
    public string NormalizedCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public decimal UnitWeightGrams { get; private set; }
    public bool IsActive { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    private Bag() { }

    private Bag(string code, string name, decimal unitWeightGrams, bool isActive, DateTime? createdAt)
    {
        SetCode(code);
        SetName(name);
        SetUnitWeightGrams(unitWeightGrams);
        IsActive = isActive;

        var now = createdAt ?? DateTime.Now;
        SetCreated(createdAt: now);
    }

    public static Bag Create(string code, string name, decimal unitWeightGrams, bool isActive = false, DateTime? createdAt = null)
    {
        return new Bag(code, name, unitWeightGrams, isActive, createdAt);
    }

    public void Update(string code, string name, decimal unitWeightGrams, DateTime? modifiedAt = null)
    {
        SetCode(code);
        SetName(name);
        SetUnitWeightGrams(unitWeightGrams);
        SetModified(modifiedAt: modifiedAt);
    }

    public void Activate(DateTime? modifiedAt = null)
    {
        IsActive = true;
        SetModified(modifiedAt: modifiedAt);
    }

    public void Deactivate(DateTime? modifiedAt = null)
    {
        IsActive = false;
        SetModified(modifiedAt: modifiedAt);
    }

    private void SetCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Bag code is required.", nameof(code));

        Code = code.Trim();
        if (Code.Length > CodeMaxLength)
            throw new ArgumentException($"Bag code cannot exceed {CodeMaxLength} characters.", nameof(code));

        NormalizedCode = Code.ToUpperInvariant();
    }

    private void SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Bag name is required.", nameof(name));

        Name = name.Trim();
    }

    private void SetUnitWeightGrams(decimal unitWeightGrams)
    {
        if (unitWeightGrams <= 0)
            throw new ArgumentOutOfRangeException(nameof(unitWeightGrams), "Bag unit weight must be greater than zero.");

        UnitWeightGrams = unitWeightGrams;
    }
}
