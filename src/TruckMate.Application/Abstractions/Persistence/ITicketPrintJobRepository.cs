using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ITicketPrintJobRepository
{
    Task AddAsync(TicketPrintJob entity, CancellationToken cancellationToken = default);
    Task<TicketPrintJob?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<TicketPrintJob?> GetActiveAsync(
        long weighTransactionId,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        CancellationToken cancellationToken = default);
    Task<TicketPrintJob?> GetNextPendingAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task<int> CountByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<TicketPrintJob>> GetRecentFailuresAsync(int take, CancellationToken cancellationToken = default);
    Task<TicketPrintJob?> GetLatestByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default);
}
