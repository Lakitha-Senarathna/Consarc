using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class MaterialRepository : IMaterialRepository
{
    private const int LookupBatchSize = 500;
    private readonly TruckMateDbContext _dbContext;
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;

    public MaterialRepository(
        TruckMateDbContext dbContext,
        IDbContextFactory<TruckMateDbContext> dbContextFactory)
    {
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
    }

    public Task<Material?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Materials.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<Material?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        // Same identity rule as MasterDataNormalizer (trim, collapsed whitespace, case-insensitive). The SQL side also
        // collapses runs of spaces so older rows stored with double spaces still match.
        var normalized = TruckMate.Domain.Services.MasterDataNormalizer.NormalizeNameKey(name);
        return _dbContext.Materials.FirstOrDefaultAsync(
            x => x.Name.ToUpper() == normalized ||
                 x.Name.ToUpper().Replace("  ", " ").Replace("  ", " ").Replace("  ", " ") == normalized,
            cancellationToken);
    }

    public Task<Material?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return _dbContext.Materials.FirstOrDefaultAsync(
            x => x.NormalizedCode == normalized,
            cancellationToken);
    }

    public async Task<IReadOnlyList<Material>> GetByNormalizedCodesAsync(
        IReadOnlyCollection<string> normalizedCodes,
        CancellationToken cancellationToken = default)
    {
        if (normalizedCodes.Count == 0)
            return Array.Empty<Material>();

        var codes = normalizedCodes
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var results = new List<Material>();
        foreach (var chunk in codes.Chunk(LookupBatchSize))
        {
            results.AddRange(await _dbContext.Materials
                .Where(x => chunk.Contains(x.NormalizedCode))
                .ToListAsync(cancellationToken));
        }

        return results.DistinctBy(x => x.Id).ToList();
    }

    public async Task<IReadOnlyList<Material>> GetErpManagedByExternalIdsAsync(
        IReadOnlyCollection<string> externalIds,
        CancellationToken cancellationToken = default)
    {
        if (externalIds.Count == 0)
            return Array.Empty<Material>();

        var ids = externalIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var results = new List<Material>();
        foreach (var chunk in ids.Chunk(LookupBatchSize))
        {
            results.AddRange(await _dbContext.Materials
                .Where(x => x.IsErpManaged && x.ExternalId != null && chunk.Contains(x.ExternalId))
                .ToListAsync(cancellationToken));
        }

        return results.DistinctBy(x => x.Id).ToList();
    }

    public async Task<IReadOnlyList<Material>> GetByNamesAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
    {
        var values = names
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (values.Length == 0)
            return Array.Empty<Material>();

        var results = new List<Material>();
        foreach (var chunk in values.Chunk(LookupBatchSize))
        {
            results.AddRange(await _dbContext.Materials
                .Where(x => chunk.Contains(x.Name))
                .ToListAsync(cancellationToken));
        }

        return results.DistinctBy(x => x.Id).ToList();
    }

    public async Task<IReadOnlyCollection<Material>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Materials
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<Material>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await dbContext.Materials
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Material entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Materials.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.Materials.CountAsync(cancellationToken);
    }
}
