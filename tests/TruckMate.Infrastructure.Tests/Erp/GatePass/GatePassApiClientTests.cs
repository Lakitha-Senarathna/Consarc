using FluentAssertions;
using Microsoft.Extensions.Logging;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

public sealed class GatePassApiClientTests
{
    private sealed class SingleClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false });
    }

    private sealed class CapturingLogger : ILogger<GatePassApiClient>
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (exception is not null)
                Messages.Add(exception.ToString());
        }
    }

    private const string Secret = "very-secret-bearer-key";

    [Fact]
    public async Task SendsTheBearerKeyAndIdempotencyKey_AndNeverLogsTheKeyOrTheBody()
    {
        using var server = MockErpServer.Start();
        server.Handler = _ => new MockResponse { Body = """{"success":true}""" };
        var logger = new CapturingLogger();
        var client = new GatePassApiClient(new SingleClientFactory(), logger);

        var response = await client.SendAsync(new GatePassHttpRequest
        {
            Method = "POST",
            Url = server.BaseUrl + "/weight/gross?secret_query=abc",
            Body = """{"gate_pass_no":"GP/1","gross_weight":9000}""",
            ApiKey = Secret,
            IdempotencyKey = "REF-1"
        });

        response.StatusCode.Should().Be(200);
        var recorded = server.Requests.Single();
        recorded.Authorization.Should().Be("Bearer " + Secret);
        recorded.IdempotencyKey.Should().Be("REF-1");
        recorded.Body.Should().Contain("GP/1");
        logger.Messages.Should().NotBeEmpty();
        logger.Messages.Should().OnlyContain(m => !m.Contains(Secret) && !m.Contains("GP/1") && !m.Contains("secret_query"));
    }

    [Fact]
    public async Task DoesNotFollowRedirects_SoTheKeyIsNeverSentToAnotherAddress()
    {
        using var other = MockErpServer.Start();
        using var server = MockErpServer.Start();
        server.Handler = _ => new MockResponse { Status = 302, Body = "{}", Location = other.BaseUrl + "/lookup" };
        var client = new GatePassApiClient(new SingleClientFactory(), new CapturingLogger());

        var response = await client.SendAsync(new GatePassHttpRequest { Method = "GET", Url = server.BaseUrl + "/lookup", ApiKey = Secret });

        response.StatusCode.Should().Be(302);
        other.Requests.Should().BeEmpty("the redirect was not followed");
    }

    [Fact]
    public async Task ReadsRetryAfter_AndReturnsTimeoutsAndRefusedConnectionsAsTransportFailures()
    {
        using var server = MockErpServer.Start();
        server.Handler = _ => new MockResponse { Status = 429, RetryAfterSeconds = 45 };
        var client = new GatePassApiClient(new SingleClientFactory(), new CapturingLogger());

        var limited = await client.SendAsync(new GatePassHttpRequest { Url = server.BaseUrl + "/lookup" });
        limited.StatusCode.Should().Be(429);
        limited.RetryAfter.Should().Be(TimeSpan.FromSeconds(45));

        server.Handler = _ => new MockResponse { Delay = TimeSpan.FromSeconds(4) };
        var slow = await client.SendAsync(new GatePassHttpRequest { Url = server.BaseUrl + "/lookup", TimeoutSeconds = 1 });
        slow.IsTransportFailure.Should().BeTrue();
        slow.ErrorType.Should().Be("Timeout");

        server.GoOffline();
        var offline = await client.SendAsync(new GatePassHttpRequest { Url = server.BaseUrl + "/lookup", TimeoutSeconds = 5 });
        offline.IsTransportFailure.Should().BeTrue();
        offline.StatusCode.Should().BeNull();
    }
}
