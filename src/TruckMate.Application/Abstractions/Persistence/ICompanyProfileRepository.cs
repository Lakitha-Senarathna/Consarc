using TruckMate.Domain.Entities;

namespace TruckMate.Application.Abstractions.Persistence;

public interface ICompanyProfileRepository
{
    Task<CompanyProfile?> GetAsync(CancellationToken cancellationToken = default);
    Task AddAsync(CompanyProfile entity, CancellationToken cancellationToken = default);
}