using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.Erp;

/// <summary>
/// Consarc ships with ERP synchronization switched off: a new installation has no ERP profile, and the pre-filled form a Super
/// Admin sees must not carry any endpoint (in particular none inherited from another customer) or any enabled endpoint.
/// </summary>
public sealed class ErpDefaultsAreDisabledTests
{
    [Fact]
    public async Task WithoutAStoredProfile_TheDefaultProfile_IsDisabled_AndHasNoEndpointOrCredential()
    {
        var service = NewService(out var profiles);

        var result = await service.GetActiveProfileAsync();

        result.IsSuccess.Should().BeTrue();
        var profile = result.Value!;
        profile.IsEnabled.Should().BeFalse();
        profile.SupplierGet.IsEnabled.Should().BeFalse();
        profile.MaterialGet.IsEnabled.Should().BeFalse();
        profile.TransactionPost.IsEnabled.Should().BeFalse();
        profile.SupplierGet.EndpointUrl.Should().BeEmpty();
        profile.MaterialGet.EndpointUrl.Should().BeEmpty();
        profile.TransactionPost.EndpointUrl.Should().BeEmpty();
        profile.OdooBaseUrl.Should().BeEmpty();
        profile.OdooDatabase.Should().BeEmpty();
        profile.OdooUsername.Should().BeEmpty();
        profile.HasApiKey.Should().BeFalse();
        profile.HasOdooCredential.Should().BeFalse();
        profiles.Verify(x => x.GetActiveAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TheDefaultProfile_IsOnlyReadNeverStored()
    {
        var unitOfWork = new Mock<IUnitOfWork>(MockBehavior.Strict);
        var service = NewService(out var profiles, unitOfWork.Object);

        await service.GetActiveProfileAsync();

        profiles.Verify(x => x.AddAsync(It.IsAny<ErpIntegrationProfile>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    public void NoErpSourceFile_ContainsAnotherCustomersEndpoint()
    {
        var root = FindRepoRoot();
        var files = new[] { "Application", "Infrastructure", "Presentation.Wpf" }
            .SelectMany(project => Directory.GetFiles(Path.Combine(root, "src", "TruckMate." + project), "*.cs", SearchOption.AllDirectories))
            .Where(x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                        !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) &&
                        !x.Contains(Path.DirectorySeparatorChar + "Migrations" + Path.DirectorySeparatorChar));

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            text.Should().NotContainEquivalentOf(".odoo.com", $"{file} must not carry a live or test Odoo address");
            text.Should().NotContainEquivalentOf("cygnusonesh", file);
        }
    }

    private static ErpConfigurationService NewService(out Mock<IErpIntegrationProfileRepository> profiles, IUnitOfWork? unitOfWork = null)
    {
        profiles = new Mock<IErpIntegrationProfileRepository>();
        profiles.Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync((ErpIntegrationProfile?)null);
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = true,
            UserId = 1,
            RoleId = 1,
            Username = "test"
        });

        return new ErpConfigurationService(
            profiles.Object,
            Mock.Of<IAuditTrailRepository>(),
            unitOfWork ?? Mock.Of<IUnitOfWork>(),
            userContext.Object,
            Mock.Of<ISecretProtector>(),
            Mock.Of<IErpRestTestClient>(),
            Mock.Of<IErpMasterDataClient>(),
            null!,
            null!,
            null!,
            Mock.Of<IDateTimeProvider>());
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (TruckMate.sln) not found.");
    }
}
