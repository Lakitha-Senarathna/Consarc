using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpSyncQueueServiceAuthorizationTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SearchAsync_ForAdminOrSuperAdmin_AllowsBoundedQueueRead(int roleId)
    {
        var outboxRepository = new Mock<IErpSyncOutboxRepository>();
        outboxRepository
            .Setup(x => x.SearchAsync(It.IsAny<ErpSyncQueueFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ErpSyncQueueItemDto>(Array.Empty<ErpSyncQueueItemDto>(), 0, 1, 100));
        var service = CreateService(roleId, outboxRepository.Object);

        var result = await service.SearchAsync(new ErpSyncQueueFilter { PageNumber = 1, PageSize = 100 });

        result.IsSuccess.Should().BeTrue();
        result.Value!.PageSize.Should().Be(100);
        outboxRepository.Verify(
            x => x.SearchAsync(It.Is<ErpSyncQueueFilter>(filter => filter.PageSize == 100), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task QueueReadOperations_ForOperator_AreDeniedBeforeRepositoryAccess()
    {
        var outboxRepository = new Mock<IErpSyncOutboxRepository>();
        var service = CreateService(4, outboxRepository.Object);

        var search = await service.SearchAsync(new ErpSyncQueueFilter { PageNumber = 1, PageSize = 100 });
        var detail = await service.GetDetailAsync(10);
        var summary = await service.GetSummaryAsync();

        search.IsSuccess.Should().BeFalse();
        detail.IsSuccess.Should().BeFalse();
        summary.IsSuccess.Should().BeFalse();
        outboxRepository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Operator_CanReadOnlySafeOperationalProjection()
    {
        var outboxRepository = new Mock<IErpSyncOutboxRepository>();
        outboxRepository.Setup(x => x.SearchOperationalAsync(1, 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<ErpOperationalQueueItemDto>(
                Array.Empty<ErpOperationalQueueItemDto>(), 0, 1, 50));
        var service = CreateService(4, outboxRepository.Object);

        var operational = await service.SearchOperationalAsync();
        var detail = await service.GetDetailAsync(10);

        operational.IsSuccess.Should().BeTrue();
        detail.IsSuccess.Should().BeFalse();
        outboxRepository.Verify(x => x.SearchOperationalAsync(1, 50, It.IsAny<CancellationToken>()), Times.Once);
        outboxRepository.Verify(x => x.GetByIdAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OperatorRetry_RequeuesFailedItemButCannotRetryProcessingItem()
    {
        var now = DateTime.UtcNow;
        var item = new ErpSyncOutbox(10, "26-00010", 1,
            ErpSyncOperationType.CompletedWeighTransaction, 4,
            "{}", "hash", "{}", "{}", null, now);
        item.MarkProcessing(now);
        item.MarkFailed(500, "ERP unavailable", null, now);
        var outboxRepository = new Mock<IErpSyncOutboxRepository>();
        outboxRepository.Setup(x => x.GetByIdForUpdateAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        var service = CreateService(4, outboxRepository.Object);

        (await service.RetryAsync(10)).IsSuccess.Should().BeTrue();
        item.Status.Should().Be(ErpSyncStatus.Pending);
        item.ManualRetryCount.Should().Be(1);

        item.MarkProcessing(now);
        (await service.RetryAsync(10)).IsSuccess.Should().BeFalse();
        item.Status.Should().Be(ErpSyncStatus.Processing);
    }

    private static ErpSyncQueueService CreateService(int roleId, IErpSyncOutboxRepository outboxRepository)
    {
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            UserId = roleId == -1 ? -1 : 10,
            Username = roleId == -1 ? "MASTERADMIN" : "user",
            RoleId = roleId,
            IsAuthenticated = true
        });
        var auditTrailRepository = new Mock<IAuditTrailRepository>();
        auditTrailRepository.Setup(x => x.AddAsync(It.IsAny<AuditTrail>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        return new ErpSyncQueueService(
            outboxRepository,
            Mock.Of<IErpSyncAttemptHistoryRepository>(),
            Mock.Of<IErpIntegrationProfileRepository>(),
            auditTrailRepository.Object,
            unitOfWork.Object,
            userContext.Object,
            Mock.Of<IDateTimeProvider>(),
            new ErpTransactionPayloadBuilder(
                Mock.Of<IWeighTransactionRepository>(),
                Mock.Of<ISupplierRepository>(),
                Mock.Of<IMaterialRepository>(),
                Mock.Of<ISriLankaTimeZoneConverter>()),
            Mock.Of<ISecretProtector>());
    }
}
