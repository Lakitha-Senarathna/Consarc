using TruckMate.Application.Printing;

namespace TruckMate.Application.Abstractions.Printing;

public interface IPrintService
{
    Task PrintTicketAsync(TicketPrintRequest request, CancellationToken cancellationToken = default);
}