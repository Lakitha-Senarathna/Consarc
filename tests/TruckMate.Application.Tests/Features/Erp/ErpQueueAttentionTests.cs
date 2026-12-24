using System.Reflection;
using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpQueueAttentionTests
{
    private static readonly DateTime Now = new(2026, 10, 16, 10, 0, 0);

    private static ErpQueueAttentionDto Counts(
        int pending = 0,
        int processing = 0,
        int failed = 0,
        int permanentlyFailed = 0,
        int succeeded = 0,
        int cancelled = 0,
        int staleProcessing = 0)
    {
        return ErpQueueAttentionDto.FromCounts(
            new Dictionary<ErpSyncStatus, int>
            {
                [ErpSyncStatus.Pending] = pending,
                [ErpSyncStatus.Processing] = processing,
                [ErpSyncStatus.Failed] = failed,
                [ErpSyncStatus.PermanentlyFailed] = permanentlyFailed,
                [ErpSyncStatus.Succeeded] = succeeded,
                [ErpSyncStatus.Cancelled] = cancelled
            },
            staleProcessing);
    }

    // ------------------------------------------------------------------ counting and message rules

    [Fact]
    public void NoRows_ShowsNoNotification()
    {
        var dto = Counts();

        dto.HasNeedsAttention.Should().BeFalse();
        dto.TotalNeedsAttention.Should().Be(0);
        dto.ToDisplayText().Should().BeEmpty();
        dto.BadgeText.Should().BeEmpty();
        ErpQueueAttentionDto.Empty.HasNeedsAttention.Should().BeFalse();
    }

    [Fact]
    public void ThreePending_ShowsThree()
    {
        var dto = Counts(pending: 3);

        dto.TotalNeedsAttention.Should().Be(3);
        dto.HasPermanentFailures.Should().BeFalse();
        dto.BadgeText.Should().Be("Odoo Sync ⚠ 3");
        dto.ToDisplayText().Should().Be("Odoo Sync: 3 transactions are waiting to sync.");
    }

    [Fact]
    public void OnePending_UsesSingularWording()
    {
        Counts(pending: 1).ToDisplayText().Should().Be("Odoo Sync: 1 transaction is waiting to sync.");
    }

    [Fact]
    public void TwoPendingAndOnePermanentlyFailed_TotalsThree_AndCallsOutTheFailure()
    {
        var dto = Counts(pending: 2, permanentlyFailed: 1);

        dto.TotalNeedsAttention.Should().Be(3);
        dto.PermanentFailedCount.Should().Be(1);
        dto.HasPermanentFailures.Should().BeTrue();
        dto.ToDisplayText().Should().Be("Odoo Sync: 2 pending, 1 failed.");
    }

    [Fact]
    public void OnlyPermanentFailures_AreCalledOutWithoutAPendingCount()
    {
        Counts(permanentlyFailed: 1).ToDisplayText().Should().Be("Odoo Sync: 1 transaction failed and needs attention.");
        Counts(permanentlyFailed: 4).ToDisplayText().Should().Be("Odoo Sync: 4 transactions failed and need attention.");
    }

    [Fact]
    public void RetryableFailed_IsCountedAsWaiting_BecauseTheWorkerWillRetryIt()
    {
        var dto = Counts(failed: 2);

        dto.RetryableFailedCount.Should().Be(2);
        dto.WaitingCount.Should().Be(2);
        dto.TotalNeedsAttention.Should().Be(2);
        dto.HasPermanentFailures.Should().BeFalse();
    }

    [Fact]
    public void SucceededAndCancelledOnly_ShowNoNotification()
    {
        var dto = Counts(succeeded: 25, cancelled: 3);

        dto.HasNeedsAttention.Should().BeFalse();
        dto.ToDisplayText().Should().BeEmpty();
    }

    [Fact]
    public void HealthyProcessingOnly_DoesNotWarn_ButStaleProcessingDoes()
    {
        Counts(processing: 2).HasNeedsAttention.Should().BeFalse();

        var stuck = Counts(processing: 2, staleProcessing: 1);
        stuck.StaleProcessingCount.Should().Be(1);
        stuck.TotalNeedsAttention.Should().Be(1);
        stuck.HasNeedsAttention.Should().BeTrue();
    }

    [Fact]
    public void StaleProcessing_CanNeverExceedProcessing()
    {
        Counts(processing: 1, staleProcessing: 5).StaleProcessingCount.Should().Be(1);
    }

    [Fact]
    public async Task WorkerSucceeding_MakesTheCountFall()
    {
        var first = Outbox(1);
        var second = Outbox(2);
        var rows = new List<ErpSyncOutbox> { first, second };
        var service = CreateService(roleId: 4, repository: RepositoryOver(rows)).Service;

        var before = (await service.GetAttentionAsync()).Value!;

        // The background worker claims and delivers the first row.
        first.MarkProcessing(Now);
        first.MarkSucceeded(200, "{}", null, Now);

        var after = (await service.GetAttentionAsync()).Value!;

        before.TotalNeedsAttention.Should().Be(2);
        after.TotalNeedsAttention.Should().Be(1);
    }

    [Fact]
    public async Task WorkerFailingTheLastAttempt_MovesTheRowFromWaitingToFailed()
    {
        var row = Outbox(1, maxRetryCount: 0);
        var service = CreateService(roleId: 4, repository: RepositoryOver(new List<ErpSyncOutbox> { row })).Service;

        (await service.GetAttentionAsync()).Value!.PermanentFailedCount.Should().Be(0);

        row.MarkProcessing(Now);
        row.MarkFailed(500, "ERP down", null, Now);

        var after = (await service.GetAttentionAsync()).Value!;
        after.PermanentFailedCount.Should().Be(1);
        after.WaitingCount.Should().Be(0);
    }

    // ------------------------------------------------------------------ service: authorization and safety

    [Theory]
    [InlineData(4, true)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    [InlineData(3, false)]
    public async Task GetAttentionAsync_IsAvailableToOperationalUsers_AndReadsOnlyCounts(int roleId, bool allowed)
    {
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository
            .Setup(x => x.GetAttentionCountsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Counts(pending: 3));
        var (service, _) = CreateService(roleId, repository.Object);

        var result = await service.GetAttentionAsync();

        result.IsSuccess.Should().Be(allowed);
        if (allowed)
        {
            result.Value!.TotalNeedsAttention.Should().Be(3);
            repository.Verify(x => x.GetAttentionCountsAsync(
                Now - ErpQueueAttentionDto.StaleProcessingAfter, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            repository.VerifyNoOtherCalls();
        }

        // Counts only: no row, payload or attempt history is ever requested for the notification.
        repository.Verify(x => x.SearchAsync(It.IsAny<ErpSyncQueueFilter>(), It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(x => x.GetByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void AttentionDto_ExposesOnlyCountsAndLabels_NoPayloadCredentialEndpointOrErrorText()
    {
        var forbidden = new[] { "payload", "key", "secret", "credential", "token", "header", "endpoint", "url", "error", "snapshot", "password" };

        var properties = typeof(ErpQueueAttentionDto).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        properties.Should().OnlyContain(p => p.PropertyType == typeof(int) || p.PropertyType == typeof(bool) || p.PropertyType == typeof(string));
        properties.Select(p => p.Name.ToLowerInvariant())
            .Should().NotContain(name => forbidden.Any(name.Contains));
    }

    [Fact]
    public async Task Operator_CannotOpenTheDetailedQueueWithPayloadsAndProfileSnapshots()
    {
        var repository = new Mock<IErpSyncOutboxRepository>();
        var (service, _) = CreateService(roleId: 4, repository.Object);

        var detail = await service.GetDetailAsync(10);
        var search = await service.SearchAsync(new ErpSyncQueueFilter { PageNumber = 1, PageSize = 10 });
        var regenerate = await service.RegenerateAsync(10);

        detail.IsSuccess.Should().BeFalse();
        search.IsSuccess.Should().BeFalse();
        regenerate.IsSuccess.Should().BeFalse();
        repository.VerifyNoOtherCalls();
    }

    [Fact]
    public void QueueService_HasNoHttpDependency_SoRetryCanOnlyRequeue()
    {
        var parameterTypes = typeof(ErpSyncQueueService)
            .GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .ToArray();

        parameterTypes.Should().NotContain(typeof(IErpTransactionPostClient));
        parameterTypes.Should().NotContain(typeof(HttpClient));
        parameterTypes.Should().NotContain(t => typeof(HttpMessageHandler).IsAssignableFrom(t));
    }

    // ------------------------------------------------------------------ retry behaviour

    [Fact]
    public async Task RetryAllEligibleAsync_RequeuesFailedAndPermanentlyFailed_WithoutTouchingOtherStates()
    {
        var failed = Outbox(1, State.Failed);
        var permanent = Outbox(2, State.PermanentlyFailed);
        var processing = Outbox(3, State.Processing);
        var succeeded = Outbox(4, State.Succeeded);
        var cancelled = Outbox(5, State.Cancelled);
        var repository = new Mock<IErpSyncOutboxRepository>();
        // The repository query only returns Failed/PermanentlyFailed; the others are included here to prove the
        // domain rule still refuses them if one ever slips through.
        repository
            .Setup(x => x.GetRetryEligibleForUpdateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { failed, permanent, processing, succeeded, cancelled });
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);

        var result = await service.RetryAllEligibleAsync();

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value.Should().Be(2);
        failed.Status.Should().Be(ErpSyncStatus.Pending);
        permanent.Status.Should().Be(ErpSyncStatus.Pending);
        processing.Status.Should().Be(ErpSyncStatus.Processing);
        succeeded.Status.Should().Be(ErpSyncStatus.Succeeded);
        cancelled.Status.Should().Be(ErpSyncStatus.Cancelled);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RetryAllEligibleAsync_WithNothingToRetry_SavesNothing()
    {
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository
            .Setup(x => x.GetRetryEligibleForUpdateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ErpSyncOutbox>());
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);

        var result = await service.RetryAllEligibleAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(0);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RetryAllEligibleAsync_IsDeniedForAuditor()
    {
        var repository = new Mock<IErpSyncOutboxRepository>();
        var (service, _) = CreateService(roleId: 3, repository.Object);

        var result = await service.RetryAllEligibleAsync();

        result.IsSuccess.Should().BeFalse();
        repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SingleRetry_RequeuesOnly_AndRefusesProcessingSucceededAndCancelledRows()
    {
        var failed = Outbox(1, State.Failed);
        var processing = Outbox(2, State.Processing);
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.Setup(x => x.GetByIdForUpdateAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(failed);
        repository.Setup(x => x.GetByIdForUpdateAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(processing);
        var (service, _) = CreateService(roleId: 4, repository.Object);

        (await service.RetryAsync(1)).IsSuccess.Should().BeTrue();
        (await service.RetryAsync(2)).IsSuccess.Should().BeFalse();

        failed.Status.Should().Be(ErpSyncStatus.Pending);
        processing.Status.Should().Be(ErpSyncStatus.Processing);
    }

    // ------------------------------------------------------------------ ERP configuration error rows

    private static ErpSyncOutbox ConfigurationErrorOutbox(long id)
    {
        var outbox = new ErpSyncOutbox(
            id, $"26-{id:00000}", 1, ErpSyncOperationType.CompletedWeighTransaction, 4,
            ErpOutboxPayloads.PayloadNotGenerated, "hash", "{}", "{}", null, Now);
        outbox.MarkPermanentlyFailed($"{ErpOutboxPayloads.ConfigurationErrorPrefix} net_weight is mapped to NetWeight.", Now);
        return outbox;
    }

    [Fact]
    public async Task ConfigurationErrorRow_IsVisibleAsAFailure_InTheAttentionBadge()
    {
        var rows = new List<ErpSyncOutbox> { ConfigurationErrorOutbox(1) };
        var (service, _) = CreateService(roleId: 4, RepositoryOver(rows));

        var attention = (await service.GetAttentionAsync()).Value!;

        attention.PermanentFailedCount.Should().Be(1);
        attention.HasPermanentFailures.Should().BeTrue();
        attention.ToDisplayText().Should().Be("Odoo Sync: 1 transaction failed and needs attention.");
    }

    [Fact]
    public async Task ConfigurationErrorRow_CannotBeRetriedAsIs_OnlyRegenerated()
    {
        var bad = ConfigurationErrorOutbox(1);
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.Setup(x => x.GetByIdForUpdateAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(bad);
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);

        var result = await service.RetryAsync(1);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(ErpOutboxPayloads.RegenerateRequiredMessage);
        bad.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RetryAllEligibleAsync_SkipsConfigurationErrorRows()
    {
        var bad = ConfigurationErrorOutbox(1);
        var failed = Outbox(2, State.Failed);
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository
            .Setup(x => x.GetRetryEligibleForUpdateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { bad, failed });
        var (service, _) = CreateService(roleId: 4, repository.Object);

        var result = await service.RetryAllEligibleAsync();

        result.Value.Should().Be(1);
        bad.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        failed.Status.Should().Be(ErpSyncStatus.Pending);
    }

    // ------------------------------------------------------------------ helpers

    [Fact]
    public async Task RetryAsync_ReloadsTheAuthoritativeRowInsideTheOperation_BeforeRequeueing()
    {
        var calls = new List<string>();
        var row = Outbox(5, State.Failed);
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.Setup(x => x.GetByIdForUpdateAsync(5, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("load"))
            .ReturnsAsync(row);
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);
        unitOfWork.Setup(x => x.ClearChanges()).Callback(() => calls.Add("clear"));

        var result = await service.RetryAsync(5);

        result.IsSuccess.Should().BeTrue();
        calls.Should().Equal("clear", "load");
        row.Status.Should().Be(ErpSyncStatus.Pending);
    }

    [Fact]
    public async Task RetryAfterTheWorkerChangedTheRow_UsesTheLatestState_NotAStaleCopy()
    {
        var firstRead = Outbox(6, State.Failed);
        var whatTheDatabaseHoldsNow = Outbox(6, State.Processing); // the worker claimed it after the first retry
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.SetupSequence(x => x.GetByIdForUpdateAsync(6, It.IsAny<CancellationToken>()))
            .ReturnsAsync(firstRead)
            .ReturnsAsync(whatTheDatabaseHoldsNow);
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);

        var first = await service.RetryAsync(6);
        var second = await service.RetryAsync(6);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeFalse();
        second.Error.Should().Contain("cannot be manually retried");
        whatTheDatabaseHoldsNow.Status.Should().Be(ErpSyncStatus.Processing, "the in-flight row is never forced back to Pending");
        unitOfWork.Verify(x => x.ClearChanges(), Times.Exactly(2));
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RetryAsync_WhenTheRowVersionChangedDuringTheSave_ReloadsAndAsksTheUserToTryAgain()
    {
        var row = Outbox(7, State.Failed);
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.Setup(x => x.GetByIdForUpdateAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException());

        var result = await service.RetryAsync(7);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("reloaded");
        unitOfWork.Verify(x => x.ClearChanges(), Times.Exactly(2));
    }

    [Fact]
    public async Task RetryAllEligibleAsync_ReloadsTheCandidatesInsideTheOperation()
    {
        var calls = new List<string>();
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.Setup(x => x.GetRetryEligibleForUpdateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("load"))
            .ReturnsAsync(new[] { Outbox(8, State.Failed) });
        var (service, unitOfWork) = CreateService(roleId: 4, repository.Object);
        unitOfWork.Setup(x => x.ClearChanges()).Callback(() => calls.Add("clear"));

        var result = await service.RetryAllEligibleAsync();

        result.Value.Should().Be(1);
        calls.Should().Equal("clear", "load");
    }

    // Same type name as EF Core's exception: the service recognises the optimistic-concurrency failure by name so the
    // Application layer needs no EF reference.
    private sealed class DbUpdateConcurrencyException : Exception
    {
    }

    private enum State { Pending, Failed, PermanentlyFailed, Processing, Succeeded, Cancelled }

    private static ErpSyncOutbox Outbox(long id, State state = State.Pending, int maxRetryCount = 4)
    {
        var outbox = new ErpSyncOutbox(
            id, $"26-{id:00000}", 1, ErpSyncOperationType.CompletedWeighTransaction,
            state == State.PermanentlyFailed ? 0 : maxRetryCount,
            "{}", "hash", "{}", "{}", null, Now);

        switch (state)
        {
            case State.Failed:
            case State.PermanentlyFailed:
                outbox.MarkProcessing(Now);
                outbox.MarkFailed(500, "ERP down", null, Now);
                break;
            case State.Processing:
                outbox.MarkProcessing(Now);
                break;
            case State.Succeeded:
                outbox.MarkProcessing(Now);
                outbox.MarkSucceeded(200, "{}", null, Now);
                break;
            case State.Cancelled:
                outbox.Cancel(Now);
                break;
        }

        return outbox;
    }

    /// <summary>Counts like the real repository does: grouped by status, stale Processing counted separately.</summary>
    private static IErpSyncOutboxRepository RepositoryOver(List<ErpSyncOutbox> rows)
    {
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository
            .Setup(x => x.GetAttentionCountsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime cutoff, CancellationToken _) => ErpQueueAttentionDto.FromCounts(
                rows.GroupBy(r => r.Status).ToDictionary(g => g.Key, g => g.Count()),
                rows.Count(r => r.Status == ErpSyncStatus.Processing
                    && r.ProcessingStartedAtUtc.HasValue
                    && r.ProcessingStartedAtUtc.Value < cutoff)));
        return repository.Object;
    }

    private static (ErpSyncQueueService Service, Mock<IUnitOfWork> UnitOfWork) CreateService(
        int roleId,
        IErpSyncOutboxRepository repository)
    {
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            UserId = roleId < 0 ? -1 : 10,
            Username = "tester",
            RoleId = roleId,
            IsAuthenticated = true
        });
        var audit = new Mock<IAuditTrailRepository>();
        audit.Setup(x => x.AddAsync(It.IsAny<AuditTrail>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        var clock = new Mock<IDateTimeProvider>();
        clock.Setup(x => x.UtcNow).Returns(Now);
        clock.Setup(x => x.Now).Returns(Now);

        var service = new ErpSyncQueueService(
            repository,
            Mock.Of<IErpSyncAttemptHistoryRepository>(),
            Mock.Of<IErpIntegrationProfileRepository>(),
            audit.Object,
            unitOfWork.Object,
            userContext.Object,
            clock.Object,
            new ErpTransactionPayloadBuilder(
                Mock.Of<IWeighTransactionRepository>(),
                Mock.Of<ISupplierRepository>(),
                Mock.Of<IMaterialRepository>(),
                Mock.Of<ISriLankaTimeZoneConverter>()),
            Mock.Of<ISecretProtector>());

        return (service, unitOfWork);
    }
}
