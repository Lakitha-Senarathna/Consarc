using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp;

public sealed class ErpTransactionPostClientHeaderTests
{
    private static readonly DateTime Now = new(2026, 7, 27, 10, 45, 0);

    [Fact]
    public async Task SendAsync_UsesTheRealProtectedHeaderValues_NotTheMaskedDisplayCopy()
    {
        var handler = new CapturingHandler();
        var client = CreateClient(handler);
        var outbox = CreateOutbox(
            maskedHeaders: """{"Authorization":"***","X-Trace":"on"}""",
            protectedHeaders: Protect("""{"Authorization":"Bearer abc123","X-Trace":"on"}"""));

        var result = await client.SendAsync(outbox);

        result.IsSuccess.Should().BeTrue(result.ErrorMessage);
        handler.Header("Authorization").Should().Be("Bearer abc123");
        handler.Header("X-Trace").Should().Be("on");
        handler.Header("x-api-key").Should().Be("real-api-key");
        handler.AllHeaderValues().Should().NotContain(ErpJsonHelper.MaskedValue);
    }

    [Fact]
    public async Task SendAsync_ConfiguredIdempotencyKeyHeader_IsSentInsteadOfBeingReplacedByTheMask()
    {
        var handler = new CapturingHandler();
        var client = CreateClient(handler);
        var outbox = CreateOutbox(
            maskedHeaders: """{"Idempotency-Key":"***"}""",
            protectedHeaders: Protect("""{"Idempotency-Key":"site-1-TX-10"}"""));

        await client.SendAsync(outbox);

        handler.Header("Idempotency-Key").Should().Be("site-1-TX-10");
    }

    [Fact]
    public async Task SendAsync_WithoutCustomIdempotencyHeader_SendsTheStableExternalReference()
    {
        var handler = new CapturingHandler();
        var client = CreateClient(handler);
        var outbox = CreateOutbox(maskedHeaders: "{}", protectedHeaders: null);

        await client.SendAsync(outbox);

        handler.Header("Idempotency-Key").Should().Be("TRUCKMATE-10-26-00010");
    }

    [Fact]
    public async Task SendAsync_ForRowsQueuedBeforeTheProtectedCopyExisted_SkipsMaskedPlaceholders()
    {
        var handler = new CapturingHandler();
        var client = CreateClient(handler);
        var outbox = CreateOutbox(
            maskedHeaders: """{"Authorization":"***","X-Trace":"on"}""",
            protectedHeaders: null);

        await client.SendAsync(outbox);

        handler.Header("Authorization").Should().BeNull("a literal *** must never be sent as a credential");
        handler.Header("X-Trace").Should().Be("on");
        handler.AllHeaderValues().Should().NotContain(ErpJsonHelper.MaskedValue);
    }

    private static string Protect(string json) =>
        "PROTECTED:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private static ErpTransactionPostClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new FakeSecretProtector(), NullLogger<ErpTransactionPostClient>.Instance);

    private static ErpSyncOutbox CreateOutbox(string maskedHeaders, string? protectedHeaders)
    {
        var snapshot = new ErpProfileSnapshotDto
        {
            ProfileId = 5,
            ProfileName = "Odoo",
            IsEnabled = true,
            IsActive = true,
            TransactionPostEnabled = true,
            TransactionPostEndpoint = "https://example.test/api/v1/weighbridge/transaction",
            TransactionHttpMethod = "POST",
            ContentType = "application/json",
            ApiKeyHeaderName = "x-api-key",
            RequestTimeoutSeconds = 30,
            TransactionHeadersJson = maskedHeaders,
            EncryptedTransactionHeadersJson = protectedHeaders,
            SnapshotCreatedAtUtc = Now
        };

        return new ErpSyncOutbox(
            10,
            "26-00010",
            5,
            ErpSyncOperationType.CompletedWeighTransaction,
            4,
            """{"net_weight":960.4}""",
            "hash",
            "{}",
            JsonSerializer.Serialize(snapshot, ErpJsonHelper.JsonOptions),
            "enc-api-key",
            Now,
            "TRUCKMATE-10-26-00010");
    }

    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plainText) => "PROTECTED:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));

        public string Unprotect(string protectedText) =>
            protectedText == "enc-api-key"
                ? "real-api-key"
                : Encoding.UTF8.GetString(Convert.FromBase64String(protectedText["PROTECTED:".Length..]));
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        private HttpRequestMessage? _request;

        public string? Header(string name) =>
            _request is not null && _request.Headers.TryGetValues(name, out var values) ? values.Single() : null;

        public IEnumerable<string> AllHeaderValues() =>
            _request?.Headers.SelectMany(x => x.Value) ?? Enumerable.Empty<string>();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _request = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
        }
    }
}
