using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Bags;

namespace TruckMate.Application.Features.Bags.Services;

public interface IBagManagementService
{
    Task<Result<IReadOnlyCollection<BagListItemDto>>> SearchAsync(
        string? searchText,
        bool includeInactive,
        CancellationToken cancellationToken = default);

    Task<Result<BagDetailsDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    Task<Result<BagDetailsDto?>> GetActiveAsync(CancellationToken cancellationToken = default);

    Task<Result<BagDetailsDto>> CreateAsync(
        CreateBagRequest request,
        CancellationToken cancellationToken = default);

    Task<Result> UpdateAsync(
        UpdateBagRequest request,
        CancellationToken cancellationToken = default);

    Task<Result> ActivateAsync(
        int id,
        byte[] rowVersion,
        CancellationToken cancellationToken = default);

    Task<Result> DeactivateAsync(
        int id,
        byte[] rowVersion,
        CancellationToken cancellationToken = default);

    Task<Result> DeleteUnusedInactiveAsync(
        int id,
        byte[] rowVersion,
        CancellationToken cancellationToken = default);
}
