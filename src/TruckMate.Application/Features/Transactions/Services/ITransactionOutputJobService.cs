using TruckMate.Application.Common;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Transactions.Services;

public interface ITransactionOutputJobService
{
    Task<Result> EnqueueTicketPrintAsync(
        WeighTransaction transaction,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        int? requestedByUserId,
        CancellationToken cancellationToken = default);

    Task<Result> EnqueuePdfGenerationAsync(
        WeighTransaction transaction,
        PdfVersionType versionType,
        int? requestedByUserId,
        CancellationToken cancellationToken = default);
}
