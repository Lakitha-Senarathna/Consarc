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

public sealed class ErpConfigurationTestPostTests
{
    [Fact]
    public async Task TestPostAsync_SendsExactEditedJsonWithoutRegeneratingSample()
    {
        var fixture = new Fixture();
        const string editedJson = """
                                  {
                                    "supplier_code": "95043",
                                    "vehicle_number": "KL-9999",
                                    "net_weight": 87.5,
                                    "test_reference": "ABC123"
                                  }
                                  """;

        var result = await fixture.Service.TestPostAsync(new ErpTestPostRequest
        {
            PayloadJson = editedJson,
            IsExplicitlyConfirmed = true
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        fixture.CapturedRequest.Should().NotBeNull();
        fixture.CapturedRequest!.BodyJson.Should().Be(editedJson);
        result.Value!.RequestBody.Should().Be(editedJson);
        fixture.RestClient.Verify(
            x => x.SendAsync(It.IsAny<ErpRestClientRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ invalid json }")]
    public async Task TestPostAsync_WhenPayloadIsEmptyOrInvalid_DoesNotSend(string payloadJson)
    {
        var fixture = new Fixture();

        var result = await fixture.Service.TestPostAsync(new ErpTestPostRequest
        {
            PayloadJson = payloadJson,
            IsExplicitlyConfirmed = true
        });

        result.IsSuccess.Should().BeFalse();
        fixture.RestClient.Verify(
            x => x.SendAsync(It.IsAny<ErpRestClientRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task TestPostAsync_WhenPayloadRootIsNotAnObject_DoesNotSend()
    {
        var fixture = new Fixture();

        var result = await fixture.Service.TestPostAsync(new ErpTestPostRequest
        {
            PayloadJson = "[1,2,3]",
            IsExplicitlyConfirmed = true
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Test payload must be a JSON object.");
        fixture.RestClient.Verify(
            x => x.SendAsync(It.IsAny<ErpRestClientRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private sealed class Fixture
    {
        public Mock<IErpRestTestClient> RestClient { get; } = new();
        public ErpRestClientRequest? CapturedRequest { get; private set; }
        public ErpConfigurationService Service { get; }

        public Fixture()
        {
            var profile = ErpIntegrationProfile.Create("Test", isEnabled: true, isActive: true);
            profile.ConfigureTransactionEndpoint(
                true,
                "https://example.test/api/transactions",
                "POST",
                "{\"X-Company\":\"TruckMate\"}",
                "{\"net_weight\":\"FinalNetWeightKilograms\"}");
            profile.StoreEncryptedApiKey("encrypted-api-key");

            var profiles = new Mock<IErpIntegrationProfileRepository>();
            profiles
                .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(profile);

            var userContext = new Mock<IUserContext>();
            userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
            {
                IsAuthenticated = true,
                UserId = -1,
                RoleId = -1,
                Username = "MASTER"
            });

            var secretProtector = new Mock<ISecretProtector>();
            secretProtector.Setup(x => x.Unprotect("encrypted-api-key")).Returns("plain-api-key");

            RestClient
                .Setup(x => x.SendAsync(It.IsAny<ErpRestClientRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ErpRestClientRequest request, CancellationToken _) =>
                {
                    CapturedRequest = request;
                    return new ErpHttpResultDto
                    {
                        IsSuccess = true,
                        StatusCode = 200,
                        Method = request.Method,
                        Url = request.Url.ToString(),
                        RequestBody = request.BodyJson
                    };
                });

            var auditTrailRepository = new Mock<IAuditTrailRepository>();
            auditTrailRepository
                .Setup(x => x.AddAsync(It.IsAny<AuditTrail>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork
                .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var timeZoneConverter = new Mock<ISriLankaTimeZoneConverter>();
            timeZoneConverter
                .Setup(x => x.ToSriLankaTime(It.IsAny<DateTime>()))
                .Returns<DateTime>(x => x);
            var payloadBuilder = new ErpTransactionPayloadBuilder(
                Mock.Of<IWeighTransactionRepository>(),
                Mock.Of<ISupplierRepository>(),
                Mock.Of<IMaterialRepository>(),
                timeZoneConverter.Object);

            Service = new ErpConfigurationService(
                profiles.Object,
                auditTrailRepository.Object,
                unitOfWork.Object,
                userContext.Object,
                secretProtector.Object,
                RestClient.Object,
                Mock.Of<IErpMasterDataClient>(),
                new ErpInboundPreviewParser(),
                payloadBuilder,
                new ErpOutboundFieldCatalog(),
                Mock.Of<IDateTimeProvider>());
        }
    }
}
