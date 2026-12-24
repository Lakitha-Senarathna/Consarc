using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Audit;

namespace TruckMate.Application.Features.Audit.Services;

public sealed class AuditLogService
{
    private readonly IAuditTrailRepository _auditTrailRepository;

    public AuditLogService(IAuditTrailRepository auditTrailRepository)
    {
        _auditTrailRepository = auditTrailRepository;
    }

    public async Task<Result<IReadOnlyCollection<AuditTrailDto>>> SearchAsync(
        DateTime? fromLocal,
        DateTime? toLocal,
        int? userId,
        string? actionType,
        CancellationToken cancellationToken = default)
    {
        try
        {
            DateTime? fromUtc = fromLocal?.ToUniversalTime();
            DateTime? toUtc = toLocal?.ToUniversalTime();

            var items = await _auditTrailRepository.SearchAsync(
                fromUtc,
                toUtc,
                userId,
                actionType,
                cancellationToken);

            var result = items
                .OrderByDescending(x => x.CreatedAtUtc)
                .Select(x => new AuditTrailDto
                {
                    Id = x.Id,
                    UserId = x.UserId,
                    ActionType = x.ActionType,
                    Description = x.Description,
                    OldValue = x.OldValue,
                    NewValue = x.NewValue,
                    CreatedAtUtc = x.CreatedAtUtc
                })
                .ToList();

            return Result<IReadOnlyCollection<AuditTrailDto>>.Success(result);
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyCollection<AuditTrailDto>>.Failure(ex.Message);
        }
    }
}