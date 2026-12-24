using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class SystemErrorReportRepository : ISystemErrorReportRepository
{
    private readonly TruckMateDbContext _dbContext;

    public SystemErrorReportRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<SystemErrorReport?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.SystemErrorReports.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyCollection<SystemErrorReport>> SearchAsync(
        ErrorSeverity? severity,
        bool? isResolved,
        CancellationToken cancellationToken = default)
    {
        IQueryable<SystemErrorReport> query = _dbContext.SystemErrorReports.AsNoTracking();

        if (severity.HasValue)
            query = query.Where(x => x.Severity == severity.Value);

        if (isResolved.HasValue)
            query = query.Where(x => x.IsResolved == isResolved.Value);

        return await query
            .OrderByDescending(x => x.OccurredAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(SystemErrorReport entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.SystemErrorReports.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountUnresolvedAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.SystemErrorReports.CountAsync(x => !x.IsResolved, cancellationToken);
    }

    public Task<int> CountUnresolvedBySeverityAsync(ErrorSeverity severity, CancellationToken cancellationToken = default)
    {
        return _dbContext.SystemErrorReports.CountAsync(
            x => !x.IsResolved && x.Severity == severity,
            cancellationToken);
    }

    public async Task<IReadOnlyCollection<SystemErrorReport>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        return await _dbContext.SystemErrorReports
            .AsNoTracking()
            .OrderByDescending(x => x.OccurredAtUtc)
            .Take(count)
            .ToListAsync(cancellationToken);
    }

    public Task<SystemErrorReport?> GetLatestUnresolvedAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.SystemErrorReports
            .AsNoTracking()
            .Where(x => !x.IsResolved)
            .OrderByDescending(x => x.OccurredAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
