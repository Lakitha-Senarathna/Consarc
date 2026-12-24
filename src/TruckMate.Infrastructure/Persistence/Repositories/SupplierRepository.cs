using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class SupplierRepository : ISupplierRepository
{
    private const int LookupBatchSize = 500;
    private readonly TruckMateDbContext _dbContext;
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;

    public SupplierRepository(
        TruckMateDbContext dbContext,
        IDbContextFactory<TruckMateDbContext> dbContextFactory)
    {
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
    }

    public Task<Supplier?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Suppliers.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<Supplier?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        // Same identity rule as MasterDataNormalizer (trim, collapsed whitespace, case-insensitive). The SQL side also
        // collapses runs of spaces so older rows stored with double spaces still match.
        var normalized = TruckMate.Domain.Services.MasterDataNormalizer.NormalizeNameKey(name);
        return _dbContext.Suppliers.FirstOrDefaultAsync(
            x => x.Name.ToUpper() == normalized ||
                 x.Name.ToUpper().Replace("  ", " ").Replace("  ", " ").Replace("  ", " ") == normalized,
            cancellationToken);
    }

    public Task<Supplier?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return _dbContext.Suppliers.FirstOrDefaultAsync(
            x => x.NormalizedCode == normalized,
            cancellationToken);
    }

    public async Task<IReadOnlyList<Supplier>> GetByNormalizedCodesAsync(
        IReadOnlyCollection<string> normalizedCodes,
        CancellationToken cancellationToken = default)
    {
        if (normalizedCodes.Count == 0)
            return Array.Empty<Supplier>();

        var codes = normalizedCodes
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var results = new List<Supplier>();
        foreach (var chunk in codes.Chunk(LookupBatchSize))
        {
            results.AddRange(await _dbContext.Suppliers
                .Where(x => chunk.Contains(x.NormalizedCode))
                .ToListAsync(cancellationToken));
        }

        return results.DistinctBy(x => x.Id).ToList();
    }

    public async Task<IReadOnlyList<Supplier>> GetErpManagedByExternalIdsAsync(
        IReadOnlyCollection<string> externalIds,
        CancellationToken cancellationToken = default)
    {
        if (externalIds.Count == 0)
            return Array.Empty<Supplier>();

        var ids = externalIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var results = new List<Supplier>();
        foreach (var chunk in ids.Chunk(LookupBatchSize))
        {
            results.AddRange(await _dbContext.Suppliers
                .Where(x => x.IsErpManaged && x.ExternalId != null && chunk.Contains(x.ExternalId))
                .ToListAsync(cancellationToken));
        }

        return results.DistinctBy(x => x.Id).ToList();
    }

    public async Task<IReadOnlyList<Supplier>> GetByNamesAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
    {
        var values = names
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (values.Length == 0)
            return Array.Empty<Supplier>();

        var results = new List<Supplier>();
        foreach (var chunk in values.Chunk(LookupBatchSize))
        {
            results.AddRange(await _dbContext.Suppliers
                .Where(x => chunk.Contains(x.Name))
                .ToListAsync(cancellationToken));
        }

        return results.DistinctBy(x => x.Id).ToList();
    }

    public async Task<IReadOnlyCollection<Supplier>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Suppliers
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<Supplier>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await dbContext.Suppliers
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Supplier entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Suppliers.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.Suppliers.CountAsync(cancellationToken);
    }
}
