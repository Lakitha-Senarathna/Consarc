using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ITransporterRepository
{
    Task<Transporter?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<Transporter?> GetByNormalizedNameAsync(string normalizedName, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Transporter>> GetActiveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<Transporter>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Transporter entity, CancellationToken cancellationToken = default);
}


//using TruckMate.Domain.Entities;

//namespace TruckMate.Application.Abstractions.Persistence;

//public interface ITransporterRepository
//{
//    Task<Transporter?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
//    Task<IReadOnlyCollection<Transporter>> GetActiveAsync(CancellationToken cancellationToken = default);
//    Task AddAsync(Transporter entity, CancellationToken cancellationToken = default);
//}
