using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpTransactionMappingValidationTests
{
    // The domain requires an HTTP method even for a disabled endpoint; the UI always supplies one.
    private static readonly ErpEndpointConfigurationDto DisabledGetEndpoint = new() { IsEnabled = false, HttpMethod = "GET" };

    private static IReadOnlyList<ErpValidationIssueDto> Validate(string json) =>
        ErpTransactionMappingValidator.Validate(ErpJsonHelper.ParseStringMap(json), ErpOutboundFieldCatalog.FieldNames);

    [Fact]
    public void NetWeightMappedToFinalNetWeightKilograms_IsValid()
    {
        Validate("""{"supplier_code":"SupplierCode","net_weight":"FinalNetWeightKilograms"}""").Should().BeEmpty();
    }

    [Fact]
    public void NetWeightSourceCasing_IsAcceptedBecauseLookupIsCaseInsensitive()
    {
        Validate("""{"net_weight":"finalnetweightkilograms"}""").Should().BeEmpty();
    }

    [Theory]
    [InlineData("NetWeight")]
    [InlineData("ScaleNetWeightKilograms")]
    [InlineData("FinalNetWeight")]
    [InlineData("NetAfterBagDeductionKilograms")]
    public void NetWeightMappedToAnyOtherRealField_IsInvalid(string source)
    {
        var issues = Validate($$"""{"net_weight":"{{source}}"}""");

        issues.Should().ContainSingle(x => x.Severity == ErpValidationSeverity.Error);
        issues.Single().Message.Should().Contain("net_weight").And.Contain("FinalNetWeightKilograms");
    }

    [Fact]
    public void NetWeightMappedToUnknownField_IsInvalidAndNotSilentlyOmitted()
    {
        var issues = Validate("""{"net_weight":"FinalNetWeightKg"}""");

        issues.Should().ContainSingle(x => x.Message.Contains("unknown TruckMate field 'FinalNetWeightKg'"));
    }

    [Fact]
    public void MissingNetWeight_IsInvalid()
    {
        var issues = Validate("""{"supplier_code":"SupplierCode"}""");

        issues.Should().ContainSingle(x => x.Field == "net_weight" && x.Message.Contains("must contain 'net_weight'"));
    }

    [Fact]
    public void AnyUnknownSource_IsInvalid()
    {
        var issues = Validate("""{"net_weight":"FinalNetWeightKilograms","po_number":"PurchaseOrderNo"}""");

        issues.Should().ContainSingle(x => x.Field == "po_number");
    }

    [Fact]
    public void DefaultMapping_IsValid()
    {
        ErpTransactionMappingValidator.Validate(
            ErpTransactionPayloadBuilder.DefaultTransactionMapping(),
            ErpOutboundFieldCatalog.FieldNames).Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"net_weight":"NetWeight"}""", "FinalNetWeightKilograms")]
    [InlineData("""{"net_weight":"FinalNetWeightKg"}""", "unknown TruckMate field")]
    [InlineData("""{"supplier_code":"SupplierCode"}""", "must contain 'net_weight'")]
    public async Task SaveAsync_WhenTransactionPostIsEnabled_RejectsInvalidNetWeightMapping(string mappingJson, string expected)
    {
        var (service, _) = CreateServiceAsSuperAdmin();

        var result = await service.SaveAsync(new SaveErpProfileRequest
        {
            SupplierGet = DisabledGetEndpoint,
            MaterialGet = DisabledGetEndpoint,
            TransactionPost = new ErpEndpointConfigurationDto
            {
                IsEnabled = true,
                EndpointUrl = "https://example.test/api/v1/weighbridge/transaction",
                HttpMethod = "POST",
                MappingJson = mappingJson
            }
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain(expected);
    }

    [Theory]
    [InlineData("""{"net_weight":"NetWeight"}""")]
    [InlineData("""{"supplier_code":"SupplierCode"}""")]
    [InlineData("""{"net_weight":"FinalNetWeightKg"}""")]
    [InlineData("{}")]
    public async Task SaveAsync_WhenTransactionPostIsDisabled_DoesNotRequireNetWeightMapping_AndSavesSafely(string mappingJson)
    {
        var (service, profiles) = CreateServiceAsSuperAdmin();

        var result = await service.SaveAsync(new SaveErpProfileRequest
        {
            SupplierGet = DisabledGetEndpoint,
            MaterialGet = DisabledGetEndpoint,
            TransactionPost = new ErpEndpointConfigurationDto
            {
                IsEnabled = false,
                HttpMethod = "POST",
                MappingJson = mappingJson
            }
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.TransactionPost.IsEnabled.Should().BeFalse();
        // The service stores normalized (indented) JSON, so compare the mapping content, not the text.
        ErpJsonHelper.ParseStringMap(result.Value.TransactionPost.MappingJson)
            .Should().BeEquivalentTo(ErpJsonHelper.ParseStringMap(mappingJson));
        result.Value.HasApiKey.Should().BeFalse();
        profiles.Verify(x => x.AddAsync(It.IsAny<ErpIntegrationProfile>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SaveAsync_WhenTransactionPostIsEnabled_WithNetWeightMappedToFinalNet_Succeeds()
    {
        var (service, profiles) = CreateServiceAsSuperAdmin();

        var result = await service.SaveAsync(new SaveErpProfileRequest
        {
            SupplierGet = DisabledGetEndpoint,
            MaterialGet = DisabledGetEndpoint,
            TransactionPost = new ErpEndpointConfigurationDto
            {
                IsEnabled = true,
                EndpointUrl = "https://example.test/api/v1/weighbridge/transaction",
                HttpMethod = "POST",
                MappingJson = """{"supplier_code":"SupplierCode","net_weight":"FinalNetWeightKilograms"}"""
            }
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.TransactionPost.IsEnabled.Should().BeTrue();
        result.Value.TransactionPost.MappingJson.Should().Contain("FinalNetWeightKilograms");
        profiles.Verify(x => x.AddAsync(It.IsAny<ErpIntegrationProfile>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SaveAsync_WhenTransactionPostIsEnabled_WithEmptyMapping_UsesTheValidDefaultMapping()
    {
        // An empty mapping means "use the default mapping", which maps net_weight to FinalNetWeightKilograms.
        var (service, _) = CreateServiceAsSuperAdmin();

        var result = await service.SaveAsync(new SaveErpProfileRequest
        {
            SupplierGet = DisabledGetEndpoint,
            MaterialGet = DisabledGetEndpoint,
            TransactionPost = new ErpEndpointConfigurationDto
            {
                IsEnabled = true,
                EndpointUrl = "https://example.test/api/v1/weighbridge/transaction",
                HttpMethod = "POST",
                MappingJson = "{}"
            }
        });

        result.IsSuccess.Should().BeTrue(result.Error);
    }

    // The unit-of-work fake runs the transactional delegate like the real UnitOfWork does; a plain
    // Mock.Of<IUnitOfWork>() skips it, so SaveAsync would then map a profile that was never created.
    private static (ErpConfigurationService Service, Mock<IErpIntegrationProfileRepository> Profiles) CreateServiceAsSuperAdmin()
    {
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = true,
            UserId = 10,
            RoleId = 1,
            Username = "superadmin"
        });

        var profiles = new Mock<IErpIntegrationProfileRepository>();
        profiles.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ErpIntegrationProfile>());
        profiles.Setup(x => x.AddAsync(It.IsAny<ErpIntegrationProfile>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var audit = new Mock<IAuditTrailRepository>();
        audit.Setup(x => x.AddAsync(It.IsAny<AuditTrail>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var clock = new Mock<IDateTimeProvider>();
        clock.Setup(x => x.UtcNow).Returns(new DateTime(2026, 7, 27, 10, 45, 0));

        var service = new ErpConfigurationService(
            profiles.Object,
            audit.Object,
            unitOfWork.Object,
            userContext.Object,
            Mock.Of<ISecretProtector>(),
            Mock.Of<IErpRestTestClient>(),
            Mock.Of<IErpMasterDataClient>(),
            null!,
            null!,
            null!,
            clock.Object);

        return (service, profiles);
    }
}
