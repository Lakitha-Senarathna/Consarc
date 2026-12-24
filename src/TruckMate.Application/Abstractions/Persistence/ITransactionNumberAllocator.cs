namespace TruckMate.Application.Abstractions.Persistence;

public interface ITransactionNumberAllocator
{
    Task<string> AllocateAsync(CancellationToken cancellationToken = default);
}