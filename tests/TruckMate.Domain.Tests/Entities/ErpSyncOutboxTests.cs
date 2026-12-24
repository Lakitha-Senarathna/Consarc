using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Tests.Entities;

public sealed class ErpSyncOutboxTests
{
    [Fact]
    public void Constructor_StartsPendingWithImmutableSnapshots()
    {
        var outbox = CreateOutbox();

        outbox.Status.Should().Be(ErpSyncStatus.Pending);
        outbox.AttemptCount.Should().Be(0);
        outbox.ExternalReference.Should().Be("TRUCKMATE-26-00001");
        outbox.PayloadSnapshot.Should().Be("{\"ticket\":\"26-00001\"}");
        outbox.CanonicalTransactionSnapshotJson.Should().Be("{\"transaction\":1}");
        outbox.ProfileSnapshotJson.Should().Be("{\"profile\":1}");
    }

    [Fact]
    public void MarkProcessing_WorksOnlyFromEligibleStates()
    {
        var outbox = CreateOutbox();
        var now = DateTime.Now;

        outbox.MarkProcessing(now);

        outbox.Status.Should().Be(ErpSyncStatus.Processing);
        outbox.AttemptCount.Should().Be(1);
        outbox.ProcessingStartedAtUtc.Should().Be(now);

        var act = () => outbox.MarkProcessing(now);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void SucceededRecord_CannotBeResent()
    {
        var outbox = CreateOutbox();
        outbox.MarkProcessing(DateTime.Now);
        outbox.MarkSucceeded(200, "ok", "ERP-1", DateTime.Now);

        var act = () => outbox.MarkProcessing(DateTime.Now);

        act.Should().Throw<InvalidOperationException>();
        outbox.Status.Should().Be(ErpSyncStatus.Succeeded);
    }

    [Fact]
    public void CancelledRecord_CannotProcess()
    {
        var outbox = CreateOutbox();
        outbox.Cancel(DateTime.Now);

        var act = () => outbox.MarkProcessing(DateTime.Now);

        act.Should().Throw<InvalidOperationException>();
        outbox.Status.Should().Be(ErpSyncStatus.Cancelled);
    }

    [Fact]
    public void RetryScheduling_KeepsAttemptCountAndSetsNextAttempt()
    {
        var outbox = CreateOutbox(maxRetryCount: 1);
        var now = DateTime.Now;

        outbox.MarkProcessing(now);
        outbox.MarkFailed(500, "error", "response", now.AddSeconds(1));
        outbox.ScheduleRetry(TimeSpan.FromMinutes(1), now.AddSeconds(2));

        outbox.Status.Should().Be(ErpSyncStatus.Failed);
        outbox.AttemptCount.Should().Be(1);
        outbox.NextAttemptAtUtc.Should().Be(now.AddSeconds(2).AddMinutes(1));
    }

    [Fact]
    public void MarkFailed_BecomesPermanentlyFailedAfterMaximumAttempts()
    {
        var outbox = CreateOutbox(maxRetryCount: 1);

        outbox.MarkProcessing(DateTime.Now);
        outbox.MarkFailed(500, "first", null, DateTime.Now);
        outbox.ScheduleRetry(TimeSpan.Zero, DateTime.Now);
        outbox.MarkProcessing(DateTime.Now);
        outbox.MarkFailed(500, "second", null, DateTime.Now);

        outbox.AttemptCount.Should().Be(2);
        outbox.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        outbox.NextAttemptAtUtc.Should().BeNull();
    }

    [Fact]
    public void RecoverStaleProcessing_ReturnsRecordToFailed()
    {
        var outbox = CreateOutbox();
        var startedAt = DateTime.Now;
        outbox.MarkProcessing(startedAt);

        outbox.RecoverStaleProcessing(startedAt.AddMinutes(10), TimeSpan.FromMinutes(5));

        outbox.Status.Should().Be(ErpSyncStatus.Failed);
        outbox.ProcessingStartedAtUtc.Should().BeNull();
        outbox.NextAttemptAtUtc.Should().NotBeNull();
    }

    [Fact]
    public void PayloadAndProfileSnapshots_RemainUnchangedAcrossTransitions()
    {
        var outbox = CreateOutbox();
        var payload = outbox.PayloadSnapshot;
        var profile = outbox.ProfileSnapshotJson;

        outbox.MarkProcessing(DateTime.Now);
        outbox.MarkFailed(500, "error", "response", DateTime.Now);

        outbox.PayloadSnapshot.Should().Be(payload);
        outbox.ProfileSnapshotJson.Should().Be(profile);
    }

    [Fact]
    public void ManualRetry_FromPermanentFailure_ResetsAttemptsAndQueuesImmediately()
    {
        var outbox = CreateOutbox(maxRetryCount: 0);
        var now = DateTime.Now;

        outbox.MarkProcessing(now);
        outbox.MarkFailed(500, "failed", null, now.AddSeconds(1));

        outbox.QueueManualRetry(now.AddMinutes(1));

        outbox.Status.Should().Be(ErpSyncStatus.Pending);
        outbox.AttemptCount.Should().Be(0);
        outbox.ManualRetryCount.Should().Be(1);
        outbox.NextAttemptAtUtc.Should().Be(now.AddMinutes(1));
    }

    [Fact]
    public void RegeneratePayload_IsBlockedForSucceededRecords()
    {
        var outbox = CreateOutbox();
        var now = DateTime.Now;
        outbox.MarkProcessing(now);
        outbox.MarkSucceeded(200, "ok", "ERP-1", now.AddSeconds(1));

        var act = () => outbox.RegeneratePayload(
            "{\"changed\":true}",
            "new-hash",
            "{\"profile\":2}",
            "new-secret",
            now.AddMinutes(1));

        act.Should().Throw<InvalidOperationException>();
        outbox.PayloadSnapshot.Should().Be("{\"ticket\":\"26-00001\"}");
    }

    private static ErpSyncOutbox CreateOutbox(int maxRetryCount = 4)
    {
        return new ErpSyncOutbox(
            1,
            "26-00001",
            1,
            ErpSyncOperationType.CompletedWeighTransaction,
            maxRetryCount,
            "{\"ticket\":\"26-00001\"}",
            "hash",
            "{\"transaction\":1}",
            "{\"profile\":1}",
            "encrypted-key",
            externalReference: "TRUCKMATE-26-00001");
    }
}
