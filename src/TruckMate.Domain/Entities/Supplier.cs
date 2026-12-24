using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class Supplier : AuditableEntity<int>
{
    private const int CodeMaxLength = 50;

    public string Code { get; private set; } = string.Empty;
    public string NormalizedCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Address { get; private set; }
    public string? Contact { get; private set; }
    public MasterDataSource Source { get; private set; }
    public string? ExternalId { get; private set; }
    public DateTime? LastSyncedAtUtc { get; private set; }
    public MasterDataConflictStatus ConflictStatus { get; private set; }
    public bool IsErpManaged { get; private set; }
    public bool IsActive { get; private set; }

    private Supplier() { }

    public Supplier(string name, string? address, string? contact)
        : this(BuildLocalCodeFromName(name), name, address, contact)
    {
    }

    public Supplier(string code, string name, string? address, string? contact)
    {
        SetCode(code);
        SetName(name);
        Address = NormalizeOptional(address);
        Contact = NormalizeOptional(contact);
        Source = MasterDataSource.Local;
        ConflictStatus = MasterDataConflictStatus.None;
        IsErpManaged = false;
        IsActive = true;
    }

    public static Supplier CreateLocal(string code, string name, string? address, string? contact)
    {
        return new Supplier(code, name, address, contact);
    }

    public static Supplier CreateErp(
        string code,
        string name,
        string? externalId,
        bool isActive,
        DateTime syncedAtUtc,
        MasterDataConflictStatus conflictStatus = MasterDataConflictStatus.None)
    {
        var supplier = new Supplier(code, name, null, null);
        supplier.Source = MasterDataSource.Erp;
        supplier.ExternalId = NormalizeOptional(externalId);
        supplier.IsErpManaged = true;
        supplier.IsActive = isActive;
        supplier.LastSyncedAtUtc = syncedAtUtc;
        supplier.ConflictStatus = conflictStatus;
        return supplier;
    }

    public void Update(string name, string? address, string? contact)
    {
        EnsureLocalEditable();
        SetName(name);
        Address = NormalizeOptional(address);
        Contact = NormalizeOptional(contact);
    }

    public void UpdateLocal(string code, string name, string? address, string? contact)
    {
        EnsureLocalEditable();
        SetCode(code);
        SetName(name);
        Address = NormalizeOptional(address);
        Contact = NormalizeOptional(contact);
    }

    public void ApplyErpSync(
        string code,
        string name,
        string? externalId,
        bool isActive,
        DateTime syncedAtUtc,
        MasterDataConflictStatus conflictStatus)
    {
        SetCode(code);
        SetName(name);
        ExternalId = NormalizeOptional(externalId);
        Source = MasterDataSource.Erp;
        IsErpManaged = true;
        IsActive = isActive;
        LastSyncedAtUtc = syncedAtUtc;
        ConflictStatus = conflictStatus;
    }

    public void Activate()
    {
        EnsureLocalEditable();
        IsActive = true;
    }

    public void Deactivate()
    {
        EnsureLocalEditable();
        IsActive = false;
    }

    private void SetCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Supplier code is required.", nameof(code));

        Code = code.Trim();
        if (Code.Length > CodeMaxLength)
            throw new ArgumentException($"Supplier code cannot exceed {CodeMaxLength} characters.", nameof(code));

        NormalizedCode = Code.ToUpperInvariant();
    }

    private void SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Supplier name is required.", nameof(name));

        Name = name.Trim();
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string BuildLocalCodeFromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Supplier name is required.", nameof(name));

        // Collapse inner whitespace so "ABC  Traders" and "ABC Traders" derive the same local code.
        var code = TruckMate.Domain.Services.MasterDataNormalizer.NormalizeNameKey(name);
        return code.Length <= CodeMaxLength ? code : code[..CodeMaxLength];
    }

    private void EnsureLocalEditable()
    {
        if (IsErpManaged)
            throw new InvalidOperationException("ERP-managed suppliers must be updated through ERP synchronization.");
    }
}
