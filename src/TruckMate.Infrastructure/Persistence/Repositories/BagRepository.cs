using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class BagRepository : IBagRepository
{
    private readonly TruckMateDbContext _dbContext;
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;

    public BagRepository(
        TruckMateDbContext dbContext,
        IDbContextFactory<TruckMateDbContext> dbContextFactory)
    {
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
    }

    public async Task<IReadOnlyCollection<Bag>> SearchAsync(string? searchText, bool includeInactive, CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.Bags.AsNoTracking();

        if (!includeInactive)
            query = query.Where(x => x.IsActive);

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var trimmed = searchText.Trim();
            var normalized = trimmed.ToUpperInvariant();
            query = query.Where(x =>
                x.NormalizedCode.Contains(normalized) ||
                EF.Functions.Like(x.Name, $"%{trimmed}%"));
        }

        return await query
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Code)
            .ToListAsync(cancellationToken);
    }

    public Task<Bag?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Bags.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<Bag?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return _dbContext.Bags.FirstOrDefaultAsync(x => x.NormalizedCode == normalized, cancellationToken);
    }

    public async Task<Bag?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var active = await dbContext.Bags
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        return active.Count == 1 ? active[0] : null;
    }

    public Task<bool> ExistsWithNormalizedCodeAsync(string normalizedCode, int? excludingId = null, CancellationToken cancellationToken = default)
    {
        var normalized = normalizedCode.Trim().ToUpperInvariant();
        var query = _dbContext.Bags.Where(x => x.NormalizedCode == normalized);

        if (excludingId.HasValue)
            query = query.Where(x => x.Id != excludingId.Value);

        return query.AnyAsync(cancellationToken);
    }

    public async Task<bool> IsUsedInTransactionsAsync(int id, CancellationToken cancellationToken = default)
    {
        if (await _dbContext.WeighTransactionBagDetails.AnyAsync(x => x.BagId == id, cancellationToken))
            return true;
        return await _dbContext.WeighTransactionBagLines.AnyAsync(x => x.BagId == id, cancellationToken);
    }

    public async Task<IReadOnlySet<int>> GetUsedBagIdsAsync(CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = await dbContext.WeighTransactionBagDetails
            .AsNoTracking()
            .Where(x => x.BagId.HasValue)
            .Select(x => x.BagId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        ids.AddRange(await dbContext.WeighTransactionBagLines
            .AsNoTracking()
            .Select(x => x.BagId)
            .Distinct()
            .ToListAsync(cancellationToken));

        return ids.ToHashSet();
    }

    public async Task AddAsync(Bag entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.Bags.AddAsync(entity, cancellationToken);
    }

    public void Remove(Bag entity)
    {
        _dbContext.Bags.Remove(entity);
    }
}
