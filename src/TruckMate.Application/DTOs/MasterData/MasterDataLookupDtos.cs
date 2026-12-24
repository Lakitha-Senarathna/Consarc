namespace TruckMate.Application.DTOs.MasterData;

public sealed record SupplierLookupDto(
    int Id,
    string Code,
    string Name,
    string? Address,
    string? Contact,
    string Source,
    bool IsErpManaged,
    bool IsActive,
    string NormalizedCode,
    string NormalizedName);

public sealed record MaterialLookupDto(
    int Id,
    string Code,
    string Name,
    string MaterialType,
    string Source,
    bool IsErpManaged,
    bool IsActive,
    string NormalizedCode,
    string NormalizedName);
