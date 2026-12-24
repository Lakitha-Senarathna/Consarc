using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Common;

namespace TruckMate.Infrastructure.Persistence.Startup;

/// <summary>Builds the read-only readiness snapshot from the database and the Super Admin configuration.</summary>
public sealed class StartupReadinessService
{
    private readonly TruckMateDbContext _dbContext;

    public StartupReadinessService(TruckMateDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <returns>The list of missing/invalid items; empty when the application is ready to reach Login.</returns>
    public async Task<IReadOnlyList<string>> CheckAsync(
        SuperAdminSettings superAdminSettings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(superAdminSettings);

        var roleNames = await _dbContext.Roles.AsNoTracking()
            .Select(x => x.RoleName)
            .ToListAsync(cancellationToken);
        var activeDirectionOptions = await _dbContext.DirectionOptions.AsNoTracking()
            .CountAsync(x => x.IsActive, cancellationToken);
        var toggles = await _dbContext.ServiceToggles.AsNoTracking()
            .Select(x => x.Feature)
            .ToListAsync(cancellationToken);
        var hasCompanyProfile = await _dbContext.CompanyProfiles.AsNoTracking().AnyAsync(cancellationToken);
        var hasIndicatorSettings = await _dbContext.IndicatorSettings.AsNoTracking().AnyAsync(cancellationToken);
        var hasPrinterSettings = await _dbContext.PrinterSettings.AsNoTracking().AnyAsync(cancellationToken);
        var pending = (await _dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).Count();

        return StartupReadinessEvaluator.Evaluate(new StartupDataSnapshot(
            roleNames,
            activeDirectionOptions,
            toggles,
            hasCompanyProfile,
            hasIndicatorSettings,
            hasPrinterSettings,
            pending,
            superAdminSettings.Username,
            superAdminSettings.PasswordHash));
    }
}
