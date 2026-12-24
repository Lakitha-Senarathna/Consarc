using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IBugReportRepository
{
    Task<BugReport?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<BugReport>> SearchAsync(
        BugReportStatus? status,
        int? reportedByUserId,
        CancellationToken cancellationToken = default);

    Task AddAsync(BugReport entity, CancellationToken cancellationToken = default);
    Task<int> CountByStatusAsync(TruckMate.Domain.Enums.BugReportStatus status, CancellationToken cancellationToken = default);
}