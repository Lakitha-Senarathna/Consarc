using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class BugReportRepository : IBugReportRepository
{
    private readonly TruckMateDbContext _dbContext;

    public BugReportRepository(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<BugReport?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.BugReports.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyCollection<BugReport>> SearchAsync(
        BugReportStatus? status,
        int? reportedByUserId,
        CancellationToken cancellationToken = default)
    {
        IQueryable<BugReport> query = _dbContext.BugReports.AsNoTracking();

        if (status.HasValue)
            query = query.Where(x => x.Status == status.Value);

        if (reportedByUserId.HasValue)
            query = query.Where(x => x.ReportedByUserId == reportedByUserId.Value);

        return await query
            .OrderByDescending(x => x.ReportedAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(BugReport entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.BugReports.AddAsync(entity, cancellationToken);
    }

    public Task<int> CountByStatusAsync(BugReportStatus status, CancellationToken cancellationToken = default)
    {
        return _dbContext.BugReports.CountAsync(x => x.Status == status, cancellationToken);
    }
}