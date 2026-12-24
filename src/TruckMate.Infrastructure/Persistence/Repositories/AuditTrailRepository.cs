using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class AuditTrailRepository : IAuditTrailRepository
{
    private readonly TruckMateDbContext _dbContext;

    public AuditTrailRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(AuditTrail entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.AuditTrails.AddAsync(entity, cancellationToken);
    }

    public async Task<IReadOnlyCollection<AuditTrail>> SearchAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        int? userId,
        string? actionType,
        CancellationToken cancellationToken = default)
    {
        IQueryable<AuditTrail> query = _dbContext.AuditTrails.AsNoTracking();

        if (fromUtc.HasValue)
            query = query.Where(x => x.CreatedAtUtc >= fromUtc.Value);

        if (toUtc.HasValue)
            query = query.Where(x => x.CreatedAtUtc <= toUtc.Value);

        if (userId.HasValue)
            query = query.Where(x => x.UserId == userId.Value);

        if (!string.IsNullOrWhiteSpace(actionType))
        {
            var normalized = actionType.Trim().ToUpperInvariant();
            query = query.Where(x => x.ActionType.ToUpper() == normalized);
        }

        return await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AuditTrail>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        return await _dbContext.AuditTrails
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(count)
            .ToListAsync(cancellationToken);
    }
}