using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ISystemErrorReportRepository
{
    Task<SystemErrorReport?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<SystemErrorReport>> SearchAsync(
        ErrorSeverity? severity,
        bool? isResolved,
        CancellationToken cancellationToken = default);

    Task AddAsync(SystemErrorReport entity, CancellationToken cancellationToken = default);

    Task<int> CountUnresolvedAsync(CancellationToken cancellationToken = default);
    Task<int> CountUnresolvedBySeverityAsync(ErrorSeverity severity, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<SystemErrorReport>> GetRecentAsync(
        int count,
        CancellationToken cancellationToken = default);

    Task<SystemErrorReport?> GetLatestUnresolvedAsync(CancellationToken cancellationToken = default);
}
