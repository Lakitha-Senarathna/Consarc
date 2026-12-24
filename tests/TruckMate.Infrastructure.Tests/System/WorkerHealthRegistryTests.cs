using FluentAssertions;
using TruckMate.Infrastructure.System;

namespace TruckMate.Infrastructure.Tests.System;

public sealed class WorkerHealthRegistryTests
{
    [Fact]
    public void GetSnapshots_ReportsRecentHeartbeatAndErrorState()
    {
        var registry = new WorkerHealthRegistry();
        var now = new DateTime(2026, 7, 30, 10, 0, 0, DateTimeKind.Utc);

        registry.MarkStarted("ERP", now.AddMinutes(-1));
        registry.MarkHeartbeat("ERP", now.AddSeconds(-30), "26-00001");
        registry.MarkError("PDF", now.AddMinutes(-2), new InvalidOperationException("PDF path unavailable"));

        var snapshots = registry.GetSnapshots(now).ToList();

        snapshots.Should().HaveCount(2);
        snapshots.Single(x => x.WorkerName == "ERP").HasRecentHeartbeat.Should().BeTrue();
        snapshots.Single(x => x.WorkerName == "ERP").CurrentItem.Should().Be("26-00001");
        snapshots.Single(x => x.WorkerName == "PDF").HasRecentError.Should().BeTrue();
        snapshots.Single(x => x.WorkerName == "PDF").LastErrorMessage.Should().Be("PDF path unavailable");
    }

    [Fact]
    public void GetSnapshots_FlagsStaleHeartbeat()
    {
        var registry = new WorkerHealthRegistry();
        var now = new DateTime(2026, 7, 30, 10, 0, 0, DateTimeKind.Utc);

        registry.MarkStarted("Mobile", now.AddMinutes(-10));

        var snapshot = registry.GetSnapshots(now).Single();

        snapshot.HasRecentHeartbeat.Should().BeFalse();
        snapshot.HasRecentError.Should().BeFalse();
    }
}
