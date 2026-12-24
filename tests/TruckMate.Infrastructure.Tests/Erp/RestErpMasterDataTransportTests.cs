using System.Net;
using System.Reflection;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp;

public sealed class RestErpMasterDataTransportTests
{
    [Fact]
    public async Task FetchSupplier_PreservesExistingGetHeadersQueryAndMappingBehavior()
    {
        CapturedRequest? captured = null;
        var handler = new StubHttpMessageHandler(async request =>
        {
            captured = await CapturedRequest.FromAsync(request);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"supplier_code":"SUP001"}]""", Encoding.UTF8, "application/json")
            };
        });
        var profile = ErpIntegrationProfile.Create("REST", true, true);
        typeof(ErpIntegrationProfile).GetProperty("Id", BindingFlags.Public | BindingFlags.Instance)!.SetValue(profile, 1);
        profile.ConfigureSupplierEndpoint(
            true,
            "https://example.test/api/suppliers?company=eco",
            "GET",
            """{"X-Company":"TruckMate"}""",
            """{"limit":"50"}""",
            """{"code":"supplier_code"}""");
        profile.StoreEncryptedApiKey("protected-key");
        var transport = new RestErpMasterDataTransport(
            new HttpClient(handler),
            new FakeSecretProtector(),
            NullLogger<RestErpMasterDataTransport>.Instance);

        var result = await transport.FetchAsync(profile, ErpMasterDataType.Supplier);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Protocol.Should().Be(ErpInboundProtocol.RestApi);
        result.Value.ResponseMappingJson.Should().Contain("supplier_code");
        captured!.Method.Should().Be("GET");
        captured.Url.Should().Be("https://example.test/api/suppliers?company=eco&limit=50");
        captured.CompanyHeader.Should().Be("TruckMate");
        captured.ApiKeyHeader.Should().Be("plain-key");
    }

    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plainText) => "protected-key";
        public string Unprotect(string protectedText) => "plain-key";
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;
        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _handler(request);
    }

    private sealed record CapturedRequest(string Method, string Url, string? CompanyHeader, string? ApiKeyHeader)
    {
        public static Task<CapturedRequest> FromAsync(HttpRequestMessage request) => Task.FromResult(new CapturedRequest(
            request.Method.Method,
            request.RequestUri!.ToString(),
            request.Headers.TryGetValues("X-Company", out var company) ? company.Single() : null,
            request.Headers.TryGetValues("x-api-key", out var apiKey) ? apiKey.Single() : null));
    }
}
