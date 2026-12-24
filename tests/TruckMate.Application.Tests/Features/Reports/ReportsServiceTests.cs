using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Application.Features.Reports.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Reports;

public sealed class ReportsServiceTests
{
    [Fact]
    public async Task GetTransactionReportAsync_UsesRepositoryReportFilter()
    {
        var filter = new TransactionReportFilter
        {
            FromDateUtc = new DateTime(2026, 4, 1),
            ToDateUtc = new DateTime(2026, 4, 21),
            SupplierId = 10,
            MaterialId = 20,
            DirectionType = DirectionType.GR,
            ReportType = TransactionReportType.CompletedOnly
        };

        var repository = new Mock<IWeighTransactionRepository>(MockBehavior.Strict);
        repository
            .Setup(x => x.SearchReportAsync(filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction>());

        var service = new ReportsService(
            repository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ITransporterRepository>(),
            Mock.Of<IDriverRepository>(),
            Mock.Of<IUserRepository>());

        var result = await service.GetTransactionReportAsync(filter);

        result.TotalRecords.Should().Be(0);
        repository.Verify(x => x.SearchReportAsync(filter, It.IsAny<CancellationToken>()), Times.Once);
    }
}
