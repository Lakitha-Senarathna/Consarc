using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp;

public sealed class ErpRestTestClientTests
{
    [Fact]
    public async Task SendAsync_AddsConfiguredHeadersAndApiKey()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async request =>
        {
            captured = request;
            capturedBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync();

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ok":true}""")
            };
        });

        var client = new ErpRestTestClient(new HttpClient(handler), NullLogger<ErpRestTestClient>.Instance);

        var result = await client.SendAsync(new ErpRestClientRequest
        {
            Url = new Uri("https://example.test/api/transactions"),
            Method = "POST",
            Headers = new Dictionary<string, string>
            {
                ["X-Company"] = "TruckMate",
                ["Authorization"] = "Bearer secret-token"
            },
            ApiKeyHeaderName = "x-api-key",
            ApiKey = "secret-value",
            BodyJson = """{"supplier_code":"SUP001"}""",
            Timeout = TimeSpan.FromSeconds(5)
        });

        result.IsSuccess.Should().BeTrue();
        captured.Should().NotBeNull();
        captured!.Headers.GetValues("X-Company").Single().Should().Be("TruckMate");
        captured.Headers.GetValues("x-api-key").Single().Should().Be("secret-value");
        capturedBody.Should().Be("""{"supplier_code":"SUP001"}""");
        result.RequestBody.Should().Be("""{"supplier_code":"SUP001"}""");
        result.RequestHeaders["X-Company"].Should().Be("TruckMate");
        result.RequestHeaders["Authorization"].Should().Be("<redacted>");
        result.RequestHeaders["x-api-key"].Should().Be("<redacted>");
        result.RequestHeaders.Values.Should().NotContain("secret-value");
        result.RequestHeaders.Values.Should().NotContain("Bearer secret-token");
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return _handler(request);
        }
    }
}
