using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class GatePassSettingsRepository : IGatePassSettingsRepository
{
    private readonly TruckMateDbContext _dbContext;
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;

    public GatePassSettingsRepository(
        TruckMateDbContext dbContext,
        IDbContextFactory<TruckMateDbContext> dbContextFactory)
    {
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
    }

    public Task<ErpGatePassSettings?> GetForUpdateAsync(CancellationToken cancellationToken = default) =>
        _dbContext.ErpGatePassSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);

    // A short-lived context per read: long-lived UI scopes never see a stale copy of the configuration.
    public async Task<ErpGatePassSettings?> GetReadOnlyAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await context.ErpGatePassSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddAsync(ErpGatePassSettings settings, CancellationToken cancellationToken = default) =>
        await _dbContext.ErpGatePassSettings.AddAsync(settings, cancellationToken);
}
