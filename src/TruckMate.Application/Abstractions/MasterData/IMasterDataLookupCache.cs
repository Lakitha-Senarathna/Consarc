using TruckMate.Application.DTOs.MasterData;

namespace TruckMate.Application.Abstractions.MasterData;

public interface IMasterDataLookupCache
{
    Task EnsureSuppliersLoadedAsync(CancellationToken cancellationToken = default);
    Task EnsureMaterialsLoadedAsync(CancellationToken cancellationToken = default);

    IReadOnlyList<SupplierLookupDto> GetSuppliers(bool includeInactive = true);
    IReadOnlyList<MaterialLookupDto> GetMaterials(bool includeInactive = true);

    IReadOnlyList<SupplierLookupDto> SearchSuppliers(string? query, int limit = 20);
    IReadOnlyList<MaterialLookupDto> SearchMaterials(string? query, int limit = 20);

    Task RefreshSuppliersAsync(CancellationToken cancellationToken = default);
    Task RefreshMaterialsAsync(CancellationToken cancellationToken = default);

    void InvalidateSuppliers();
    void InvalidateMaterials();
}
