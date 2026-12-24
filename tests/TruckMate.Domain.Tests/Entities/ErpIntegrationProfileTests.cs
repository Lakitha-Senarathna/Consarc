using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Tests.Entities;

public sealed class ErpIntegrationProfileTests
{
    [Fact]
    public void Create_UsesDefaultSettings()
    {
        var profile = ErpIntegrationProfile.Create("Default");

        profile.RequestTimeoutSeconds.Should().Be(30);
        profile.WorkerPollingSeconds.Should().Be(30);
        profile.ProcessingRecoveryMinutes.Should().Be(5);
        profile.MaxRetryCount.Should().Be(4);
        profile.RetryDelay1Seconds.Should().Be(60);
        profile.RetryDelay2Seconds.Should().Be(300);
        profile.RetryDelay3Seconds.Should().Be(900);
        profile.RetryDelay4Seconds.Should().Be(1800);
        profile.ApiKeyHeaderName.Should().Be("x-api-key");
        profile.ContentType.Should().Be("application/json");
        profile.OptionalFieldBehavior.Should().Be(OptionalFieldBehavior.Omit);
        profile.SupplierGetEnabled.Should().BeTrue();
        profile.MaterialGetEnabled.Should().BeTrue();
        profile.TransactionPostEnabled.Should().BeTrue();
        profile.OutboundDateTimeFormat.Should().Be("yyyy-MM-dd HH:mm:ss");
        profile.SupplierInboundProtocol.Should().Be(ErpInboundProtocol.RestApi);
        profile.MaterialInboundProtocol.Should().Be(ErpInboundProtocol.RestApi);
        profile.SupplierModel.Should().Be("res.partner");
        profile.SupplierCodeField.Should().Be("x_studio_reference");
        profile.MaterialModel.Should().Be("product.product");
        profile.MaterialCodeField.Should().Be("default_code");
        profile.EncryptedOdooCredential.Should().BeNull();
    }

    [Fact]
    public void ConfigureTimeouts_RejectsInvalidTimeout()
    {
        var profile = ErpIntegrationProfile.Create("Default");

        var act = () => profile.ConfigureTimeouts(0, 30, 5);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ConfigureRetryPolicy_RejectsInvalidRetryValues()
    {
        var profile = ErpIntegrationProfile.Create("Default");

        var act = () => profile.ConfigureRetryPolicy(4, 60, 0, 900, 1800);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ConfigureEndpoints_TrimsAndStoresJsonConfiguration()
    {
        var profile = ErpIntegrationProfile.Create("Default");

        profile.ConfigureSupplierEndpoint(
            true,
            " https://example.test/suppliers ",
            " get ",
            """{ "Accept": "application/json" }""",
            """{ "limit": "10" }""",
            """{ "code": "code" }""");
        profile.ConfigureTransactionEndpoint(
            true,
            " https://example.test/transactions ",
            " post ",
            "{}",
            """{ "supplier_code": "SupplierCode" }""");

        profile.SupplierGetEndpoint.Should().Be("https://example.test/suppliers");
        profile.SupplierHttpMethod.Should().Be("GET");
        profile.SupplierQueryParametersJson.Should().Contain("limit");
        profile.TransactionPostEndpoint.Should().Be("https://example.test/transactions");
        profile.TransactionHttpMethod.Should().Be("POST");
    }
}
