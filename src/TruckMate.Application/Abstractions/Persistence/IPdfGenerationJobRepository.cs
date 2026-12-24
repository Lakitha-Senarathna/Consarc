using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IPdfGenerationJobRepository
{
    Task AddAsync(PdfGenerationJob entity, CancellationToken cancellationToken = default);
    Task<PdfGenerationJob?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<PdfGenerationJob?> GetActiveAsync(
        long weighTransactionId,
        PdfVersionType versionType,
        CancellationToken cancellationToken = default);
    Task<PdfGenerationJob?> GetNextPendingAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task<int> CountByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<PdfGenerationJob>> GetRecentFailuresAsync(int take, CancellationToken cancellationToken = default);
    Task<PdfGenerationJob?> GetLatestByStatusAsync(OutputJobStatus status, CancellationToken cancellationToken = default);
}
