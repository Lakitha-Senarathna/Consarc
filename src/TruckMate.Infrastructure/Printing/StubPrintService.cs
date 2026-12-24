using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Printing;

namespace TruckMate.Infrastructure.Printing;

public sealed class StubPrintService : IPrintService
{
    public Task PrintTicketAsync(TicketPrintRequest request, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}