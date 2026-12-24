using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class Material : AuditableEntity<int>
{
    private const int CodeMaxLength = 50;
    public const string LocalDefaultMaterialType = "General";

    public string Code { get; private set; } = string.Empty;
    public string NormalizedCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string MaterialType { get; private set; } = string.Empty;
    public MasterDataSource Source { get; private set; }
    public string? ExternalId { get; private set; }
    public DateTime? LastSyncedAtUtc { get; private set; }
    public MasterDataConflictStatus ConflictStatus { get; private set; }
    public bool IsErpManaged { get; private set; }
    public bool IsActive { get; private set; }

    private Material() { }

    public Material(string name, string materialType)
        : this(BuildLocalCodeFromName(name), name, materialType)
    {
    }

    public Material(string code, string name, string materialType)
    {
        SetCode(code);
        SetName(name);
        SetMaterialType(materialType);
        Source = MasterDataSource.Local;
        ConflictStatus = MasterDataConflictStatus.None;
        IsErpManaged = false;
        IsActive = true;
    }

    public static Material CreateLocal(string code, string name, string materialType)
    {
        return new Material(code, name, materialType);
    }

    public static Material CreateErp(
        string code,
        string name,
        string materialType,
        string? externalId,
        bool isActive,
        DateTime syncedAtUtc,
        MasterDataConflictStatus conflictStatus = MasterDataConflictStatus.None)
    {
        var material = new Material(code, name, materialType);
        material.Source = MasterDataSource.Erp;
        material.ExternalId = NormalizeOptional(externalId);
        material.IsErpManaged = true;
        material.IsActive = isActive;
        material.LastSyncedAtUtc = syncedAtUtc;
        material.ConflictStatus = conflictStatus;
        return material;
    }

    public void Update(string name, string materialType)
    {
        EnsureLocalEditable();
        SetName(name);
        SetMaterialType(materialType);
    }

    public void UpdateLocal(string code, string name, string materialType)
    {
        EnsureLocalEditable();
        SetCode(code);
        SetName(name);
        SetMaterialType(materialType);
    }

    public void ApplyErpSync(
        string code,
        string name,
        string materialType,
        string? externalId,
        bool isActive,
        DateTime syncedAtUtc,
        MasterDataConflictStatus conflictStatus)
    {
        SetCode(code);
        SetName(name);
        SetMaterialType(materialType);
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
            throw new ArgumentException("Material code is required.", nameof(code));

        Code = code.Trim();
        if (Code.Length > CodeMaxLength)
            throw new ArgumentException($"Material code cannot exceed {CodeMaxLength} characters.", nameof(code));

        NormalizedCode = Code.ToUpperInvariant();
    }

    private void SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Material name is required.", nameof(name));

        Name = name.Trim();
    }

    private void SetMaterialType(string materialType)
    {
        if (string.IsNullOrWhiteSpace(materialType))
            throw new ArgumentException("Material type is required.", nameof(materialType));

        MaterialType = materialType.Trim();
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string BuildLocalCodeFromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Material name is required.", nameof(name));

        // Collapse inner whitespace so "ABC  Traders" and "ABC Traders" derive the same local code.
        var code = TruckMate.Domain.Services.MasterDataNormalizer.NormalizeNameKey(name);
        return code.Length <= CodeMaxLength ? code : code[..CodeMaxLength];
    }

    private void EnsureLocalEditable()
    {
        if (IsErpManaged)
            throw new InvalidOperationException("ERP-managed materials must be updated through ERP synchronization.");
    }
}
