using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Tests.Entities;

public sealed class ErpMasterDataSyncRunTests
{
    [Fact]
    public void MarkPreviewed_StoresCountsAndKeepsItemsInRun()
    {
        var startedAt = new DateTime(2026, 7, 27, 10, 0, 0, DateTimeKind.Utc);
        var completedAt = startedAt.AddSeconds(2);
        var run = ErpMasterDataSyncRun.Start(
            ErpMasterDataType.Supplier,
            1,
            2,
            "admin",
            "https://example.test/suppliers",
            """{"code":"supplier_code"}""",
            startedAt);

        run.AddItem(ErpMasterDataSyncItem.Create(
            ErpMasterDataItemAction.Insert,
            3,
            "odoo-1",
            " SUP001 ",
            "Demo Supplier",
            null,
            true,
            null,
            null,
            null,
            "New ERP record will be inserted.",
            startedAt));

        run.MarkPreviewed(1, 1, 1, 0, 0, 0, 0, 0, 0, 25, completedAt);

        run.Status.Should().Be(ErpMasterDataSyncStatus.Previewed);
        run.ReceivedCount.Should().Be(1);
        run.InsertedCount.Should().Be(1);
        run.DurationMilliseconds.Should().Be(25);
        run.CompletedAtUtc.Should().Be(completedAt);
        run.Items.Single().SourceIndex.Should().Be(3);
        run.Items.Single().NormalizedCode.Should().Be("SUP001");
    }

    [Fact]
    public void MarkCommitted_WithInvalidOrConflictCounts_CompletesWithWarnings()
    {
        var now = new DateTime(2026, 7, 27, 10, 0, 0, DateTimeKind.Utc);
        var run = ErpMasterDataSyncRun.Start(
            ErpMasterDataType.Material,
            1,
            2,
            "admin",
            null,
            null,
            now);
        run.MarkPreviewed(3, 2, 1, 0, 0, 0, 0, 1, 1, 10, now.AddSeconds(1));

        run.MarkCommitted(1, 0, 0, 0, 0, 1, 1, now.AddSeconds(2));

        run.Status.Should().Be(ErpMasterDataSyncStatus.CompletedWithWarnings);
        run.ConflictCount.Should().Be(1);
        run.InvalidCount.Should().Be(1);
    }

    [Fact]
    public void MarkCommitted_WithSkippedRows_CompletesWithWarnings()
    {
        var now = new DateTime(2026, 7, 27, 10, 0, 0, DateTimeKind.Utc);
        var run = ErpMasterDataSyncRun.Start(
            ErpMasterDataType.Supplier,
            1,
            2,
            "admin",
            null,
            null,
            now);
        run.MarkPreviewed(2, 2, 1, 0, 0, 0, 1, 0, 0, 10, now.AddSeconds(1));

        run.MarkCommitted(1, 0, 0, 0, 1, 0, 0, now.AddSeconds(2));

        run.Status.Should().Be(ErpMasterDataSyncStatus.CompletedWithWarnings);
        run.SkippedCount.Should().Be(1);
    }
}
