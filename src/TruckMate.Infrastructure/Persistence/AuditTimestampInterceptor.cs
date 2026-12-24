using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TruckMate.Application.Abstractions.Time;

namespace TruckMate.Infrastructure.Persistence;

/// <summary>
/// Central safety net for the creation timestamp. Several entities (notably <c>AuditTrail</c>) never call
/// <c>SetCreated</c>, so their rows were stored with <c>CreatedAtUtc = 0001-01-01</c>. Any newly added row whose
/// <c>CreatedAtUtc</c> is still unset is stamped here from <see cref="IDateTimeProvider"/> (the project convention
/// is that "Utc" columns hold local time, which is what the provider returns). Rows that already carry a
/// timestamp are never overwritten, and there is no historical backfill.
/// </summary>
public sealed class AuditTimestampInterceptor : SaveChangesInterceptor
{
    private const string CreatedAtPropertyName = "CreatedAtUtc";

    private readonly IDateTimeProvider _dateTimeProvider;

    public AuditTimestampInterceptor(IDateTimeProvider dateTimeProvider)
    {
        _dateTimeProvider = dateTimeProvider;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        StampCreatedTimestamps(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        StampCreatedTimestamps(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public void StampCreatedTimestamps(DbContext? context)
    {
        if (context is null)
            return;

        DateTime? now = null;
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State != EntityState.Added)
                continue;

            var property = entry.Metadata.FindProperty(CreatedAtPropertyName);
            if (property is null || property.ClrType != typeof(DateTime))
                continue;

            var propertyEntry = entry.Property(CreatedAtPropertyName);
            if (propertyEntry.CurrentValue is DateTime current && current == default)
                propertyEntry.CurrentValue = now ??= _dateTimeProvider.UtcNow;
        }
    }
}
