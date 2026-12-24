using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Features.MasterData.Services;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Caching;

public sealed class MasterDataLookupCache : IMasterDataLookupCache
{
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;
    private readonly SemaphoreSlim _supplierLoadLock = new(1, 1);
    private readonly SemaphoreSlim _materialLoadLock = new(1, 1);

    private IReadOnlyList<SupplierLookupDto>? _supplierSnapshot;
    private IReadOnlyList<SupplierLookupDto>? _activeSupplierSnapshot;
    private IReadOnlyList<MaterialLookupDto>? _materialSnapshot;
    private IReadOnlyList<MaterialLookupDto>? _activeMaterialSnapshot;
    private long _supplierGeneration;
    private long _materialGeneration;

    public MasterDataLookupCache(IDbContextFactory<TruckMateDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
    }

    public async Task EnsureSuppliersLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _supplierSnapshot) is not null)
            return;

        await _supplierLoadLock.WaitAsync(cancellationToken);
        try
        {
            while (Volatile.Read(ref _supplierSnapshot) is null)
            {
                var generation = Volatile.Read(ref _supplierGeneration);
                var snapshot = await LoadSuppliersAsync(cancellationToken);
                if (generation == Volatile.Read(ref _supplierGeneration))
                    PublishSuppliers(snapshot);
            }
        }
        finally
        {
            _supplierLoadLock.Release();
        }
    }

    public async Task EnsureMaterialsLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _materialSnapshot) is not null)
            return;

        await _materialLoadLock.WaitAsync(cancellationToken);
        try
        {
            while (Volatile.Read(ref _materialSnapshot) is null)
            {
                var generation = Volatile.Read(ref _materialGeneration);
                var snapshot = await LoadMaterialsAsync(cancellationToken);
                if (generation == Volatile.Read(ref _materialGeneration))
                    PublishMaterials(snapshot);
            }
        }
        finally
        {
            _materialLoadLock.Release();
        }
    }

    public IReadOnlyList<SupplierLookupDto> GetSuppliers(bool includeInactive = true)
    {
        return includeInactive
            ? Volatile.Read(ref _supplierSnapshot) ?? throw CacheNotLoaded("Supplier")
            : Volatile.Read(ref _activeSupplierSnapshot) ?? throw CacheNotLoaded("Supplier");
    }

    public IReadOnlyList<MaterialLookupDto> GetMaterials(bool includeInactive = true)
    {
        return includeInactive
            ? Volatile.Read(ref _materialSnapshot) ?? throw CacheNotLoaded("Material")
            : Volatile.Read(ref _activeMaterialSnapshot) ?? throw CacheNotLoaded("Material");
    }

    public IReadOnlyList<SupplierLookupDto> SearchSuppliers(string? query, int limit = 20)
    {
        return MasterDataLookupSearch.Suppliers(GetSuppliers(includeInactive: false), query, limit);
    }

    public IReadOnlyList<MaterialLookupDto> SearchMaterials(string? query, int limit = 20)
    {
        return MasterDataLookupSearch.Materials(GetMaterials(includeInactive: false), query, limit);
    }

    public async Task RefreshSuppliersAsync(CancellationToken cancellationToken = default)
    {
        await _supplierLoadLock.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var generation = Volatile.Read(ref _supplierGeneration);
                var snapshot = await LoadSuppliersAsync(cancellationToken);
                if (generation != Volatile.Read(ref _supplierGeneration))
                    continue;

                PublishSuppliers(snapshot);
                return;
            }
        }
        finally
        {
            _supplierLoadLock.Release();
        }
    }

    public async Task RefreshMaterialsAsync(CancellationToken cancellationToken = default)
    {
        await _materialLoadLock.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var generation = Volatile.Read(ref _materialGeneration);
                var snapshot = await LoadMaterialsAsync(cancellationToken);
                if (generation != Volatile.Read(ref _materialGeneration))
                    continue;

                PublishMaterials(snapshot);
                return;
            }
        }
        finally
        {
            _materialLoadLock.Release();
        }
    }

    public void InvalidateSuppliers()
    {
        Interlocked.Increment(ref _supplierGeneration);
        Volatile.Write(ref _supplierSnapshot, null);
        Volatile.Write(ref _activeSupplierSnapshot, null);
    }

    public void InvalidateMaterials()
    {
        Interlocked.Increment(ref _materialGeneration);
        Volatile.Write(ref _materialSnapshot, null);
        Volatile.Write(ref _activeMaterialSnapshot, null);
    }

    private async Task<SupplierLookupDto[]> LoadSuppliersAsync(CancellationToken cancellationToken)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Suppliers
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.Name,
                x.Address,
                x.Contact,
                x.Source,
                x.IsErpManaged,
                x.IsActive
            })
            .ToListAsync(cancellationToken);

        return rows.Select(x => new SupplierLookupDto(
                x.Id,
                x.Code,
                x.Name,
                x.Address,
                x.Contact,
                x.Source.ToString(),
                x.IsErpManaged,
                x.IsActive,
                Normalize(x.Code),
                Normalize(x.Name)))
            .ToArray();
    }

    private async Task<MaterialLookupDto[]> LoadMaterialsAsync(CancellationToken cancellationToken)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Materials
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.Name,
                x.MaterialType,
                x.Source,
                x.IsErpManaged,
                x.IsActive
            })
            .ToListAsync(cancellationToken);

        return rows.Select(x => new MaterialLookupDto(
                x.Id,
                x.Code,
                x.Name,
                x.MaterialType,
                x.Source.ToString(),
                x.IsErpManaged,
                x.IsActive,
                Normalize(x.Code),
                Normalize(x.Name)))
            .ToArray();
    }

    private void PublishSuppliers(SupplierLookupDto[] snapshot)
    {
        Volatile.Write(
            ref _activeSupplierSnapshot,
            Array.AsReadOnly(snapshot.Where(x => x.IsActive).ToArray()));
        Volatile.Write(ref _supplierSnapshot, Array.AsReadOnly(snapshot));
    }

    private void PublishMaterials(MaterialLookupDto[] snapshot)
    {
        Volatile.Write(
            ref _activeMaterialSnapshot,
            Array.AsReadOnly(snapshot.Where(x => x.IsActive).ToArray()));
        Volatile.Write(ref _materialSnapshot, Array.AsReadOnly(snapshot));
    }

    private static string Normalize(string value) => value.Trim().ToUpperInvariant();

    private static InvalidOperationException CacheNotLoaded(string type)
    {
        return new InvalidOperationException($"{type} master-data cache has not been loaded.");
    }
}
