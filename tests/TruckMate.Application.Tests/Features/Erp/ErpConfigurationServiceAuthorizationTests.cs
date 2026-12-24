using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.Services;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpConfigurationServiceAuthorizationTests
{
    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task GetActiveProfileAsync_EnforcesSuperAdminIdentityModel(int roleId, bool expectedAllowed)
    {
        var profiles = new Mock<IErpIntegrationProfileRepository>();
        profiles.Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync((TruckMate.Domain.Entities.ErpIntegrationProfile?)null);
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = true,
            UserId = roleId,
            RoleId = roleId,
            Username = "test"
        });
        var service = new ErpConfigurationService(
            profiles.Object,
            Mock.Of<IAuditTrailRepository>(),
            Mock.Of<IUnitOfWork>(),
            userContext.Object,
            Mock.Of<ISecretProtector>(),
            Mock.Of<IErpRestTestClient>(),
            Mock.Of<IErpMasterDataClient>(),
            null!,
            null!,
            null!,
            Mock.Of<IDateTimeProvider>());

        var result = await service.GetActiveProfileAsync();

        result.IsSuccess.Should().Be(expectedAllowed);
        if (!expectedAllowed)
            result.Error.Should().Be("Only Super Admin can manage ERP integration settings.");
    }
}
