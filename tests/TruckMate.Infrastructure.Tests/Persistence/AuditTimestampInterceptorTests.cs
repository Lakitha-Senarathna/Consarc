using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Domain.Entities;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Tests.Persistence;

/// <summary>
/// The interceptor must stamp ONLY rows that are being inserted (EntityState.Added) and whose CreatedAtUtc is unset.
/// Note for fixtures: AuditTrail.Id is a store-generated long, so DbSet.Attach on an object whose Id is still 0 is
/// tracked as Added (EF treats a default generated key as "new"). A row that stands in for an existing database row
/// therefore needs a real key, and every test asserts the tracked state to keep the fixture honest.
/// </summary>
public sealed class AuditTimestampInterceptorTests
{
    private static readonly DateTime FixedNow = new(2026, 7, 27, 10, 45, 0);

    [Fact]
    public void Added_WithDefaultTimestamp_IsStampedFromTheDateTimeProvider()
    {
        using var context = CreateContext();
        var audit = NewAudit();
        audit.CreatedAtUtc.Should().Be(default, "the entity itself never sets the timestamp");
        context.AuditTrails.Add(audit);
        context.Entry(audit).State.Should().Be(EntityState.Added);

        Stamp(context);

        audit.CreatedAtUtc.Should().Be(FixedNow);
    }

    [Fact]
    public void Added_WithAnExplicitTimestamp_IsPreserved()
    {
        using var context = CreateContext();
        var explicitTime = new DateTime(2026, 1, 2, 3, 4, 5);
        var audit = NewAudit();
        audit.SetCreated(createdAt: explicitTime);
        context.AuditTrails.Add(audit);
        context.Entry(audit).State.Should().Be(EntityState.Added);

        Stamp(context);

        audit.CreatedAtUtc.Should().Be(explicitTime);
    }

    [Fact]
    public void Unchanged_WithDefaultTimestamp_IsNeverBackfilled()
    {
        using var context = CreateContext();
        var audit = ExistingAudit(context);
        context.Entry(audit).State.Should().Be(EntityState.Unchanged, "this stands in for a row loaded from the database");

        Stamp(context);

        audit.CreatedAtUtc.Should().Be(default, "historical 0001-01-01 rows are not backfilled in this release");
        context.Entry(audit).State.Should().Be(EntityState.Unchanged);
    }

    [Fact]
    public void Modified_WithDefaultTimestamp_IsNeverBackfilled()
    {
        using var context = CreateContext();
        var audit = ExistingAudit(context);
        context.Entry(audit).State = EntityState.Modified;
        context.Entry(audit).State.Should().Be(EntityState.Modified);

        Stamp(context);

        audit.CreatedAtUtc.Should().Be(default);
        context.Entry(audit).State.Should().Be(EntityState.Modified);
    }

    [Fact]
    public void Deleted_KeepsItsTimestamp()
    {
        using var context = CreateContext();
        var audit = ExistingAudit(context);
        context.AuditTrails.Remove(audit);
        context.Entry(audit).State.Should().Be(EntityState.Deleted);

        Stamp(context);

        audit.CreatedAtUtc.Should().Be(default);
        context.Entry(audit).State.Should().Be(EntityState.Deleted);
    }

    [Fact]
    public void Added_RowsAreStampedAlongsideUntouchedExistingRows()
    {
        using var context = CreateContext();
        var existing = ExistingAudit(context);
        var added = NewAudit();
        context.AuditTrails.Add(added);

        Stamp(context);

        added.CreatedAtUtc.Should().Be(FixedNow);
        existing.CreatedAtUtc.Should().Be(default);
    }

    private static AuditTrail NewAudit() => new(null, "Login", "User signed in", null, null);

    /// <summary>An audit row that EF sees as already stored: non-default key, attached as Unchanged.</summary>
    private static AuditTrail ExistingAudit(TruckMateDbContext context)
    {
        var audit = NewAudit();
        typeof(AuditTrail).GetProperty(nameof(AuditTrail.Id))!.SetValue(audit, 42L);
        context.AuditTrails.Attach(audit);
        return audit;
    }

    private static void Stamp(TruckMateDbContext context) =>
        new AuditTimestampInterceptor(new FixedClock()).StampCreatedTimestamps(context);

    private static TruckMateDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TruckMateDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=TruckMate_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        return new TruckMateDbContext(options);
    }

    private sealed class FixedClock : IDateTimeProvider
    {
        public DateTime Now => FixedNow;
        public DateTime UtcNow => FixedNow;
    }
}
