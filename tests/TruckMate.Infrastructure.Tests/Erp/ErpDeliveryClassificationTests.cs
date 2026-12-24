using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp;

public sealed class ErpDeliveryClassificationTests
{
    private static readonly DateTime Now = new(2026, 7, 27, 10, 45, 0);

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(422)]
    public void Classify_ClientErrorsThatCannotSucceedOnRetry_AreNotRetried(int status)
    {
        ErpDeliveryClassifier.Classify(Failed(status)).Should().Be(ErpDeliveryOutcome.PermanentFailure);
    }

    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public void Classify_TransientStatuses_AreRetried(int status)
    {
        ErpDeliveryClassifier.Classify(Failed(status)).Should().Be(ErpDeliveryOutcome.Retry);
    }

    [Theory]
    [InlineData("Timeout")]
    [InlineData("HttpRequestException")]
    [InlineData("SocketException")]
    public void Classify_NoResponse_IsRetried(string errorType)
    {
        var result = new ErpTransactionPostResult { IsSuccess = false, ErrorType = errorType, ErrorMessage = "x" };

        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.Retry);
    }

    [Fact]
    public void Classify_ConfigurationErrorWithoutResponse_IsNotRetried()
    {
        var result = new ErpTransactionPostResult { IsSuccess = false, ErrorType = "Configuration", ErrorMessage = "x" };

        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.PermanentFailure);
    }

    [Fact]
    public void Classify_Success_IsSucceeded()
    {
        var result = new ErpTransactionPostResult { IsSuccess = true, StatusCode = 200 };

        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.Succeeded);
    }

    [Fact]
    public void Classify_Conflict409_IsNeverAssumedDelivered()
    {
        var outcome = ErpDeliveryClassifier.Classify(Failed(409));

        outcome.Should().Be(ErpDeliveryOutcome.PermanentFailure);
        outcome.Should().NotBe(ErpDeliveryOutcome.DuplicateReconciled);
        ErpDeliveryClassifier.DescribePermanentFailure(Failed(409)).Should().Contain("Check in Odoo");
    }

    [Fact]
    public void GetRetryAfter_IsHonouredButCappedAtOneHour()
    {
        ErpDeliveryClassifier.GetRetryAfter(new ErpTransactionPostResult { RetryAfter = TimeSpan.FromSeconds(90) })
            .Should().Be(TimeSpan.FromSeconds(90));
        ErpDeliveryClassifier.GetRetryAfter(new ErpTransactionPostResult { RetryAfter = TimeSpan.FromDays(2) })
            .Should().Be(TimeSpan.FromHours(1));
        ErpDeliveryClassifier.GetRetryAfter(new ErpTransactionPostResult()).Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_429WithRetryAfterHeader_ReportsRetryableStatusAndWait()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)429);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return response;
        });

        var result = await CreateClient(handler).SendAsync(CreateOutbox());

        result.StatusCode.Should().Be(429);
        result.RetryAfter.Should().Be(TimeSpan.FromSeconds(120));
        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.Retry);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task SendAsync_400And401_ClassifyAsNoAutomaticRetry(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(status));

        var result = await CreateClient(handler).SendAsync(CreateOutbox());

        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.PermanentFailure);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task SendAsync_429And500_ClassifyAsRetry(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(status));

        var result = await CreateClient(handler).SendAsync(CreateOutbox());

        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.Retry);
    }

    [Fact]
    public async Task SendAsync_NetworkFailure_ClassifiesAsRetry()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));

        var result = await CreateClient(handler).SendAsync(CreateOutbox());

        result.StatusCode.Should().BeNull();
        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.Retry);
    }

    [Fact]
    public async Task SendAsync_SameOutboxRow_SendsTheSameIdempotencyKeyOnEveryAttempt()
    {
        var keys = new List<string?>();
        var handler = new StubHandler(request =>
        {
            keys.Add(request.Headers.TryGetValues("Idempotency-Key", out var values) ? values.Single() : null);
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        var client = CreateClient(handler);
        var outbox = CreateOutbox();

        await client.SendAsync(outbox);
        await client.SendAsync(outbox);

        keys.Should().Equal("TRUCKMATE-10-26-00010", "TRUCKMATE-10-26-00010");
    }

    [Fact]
    public async Task SendAsync_PayloadNeverGenerated_MakesNoHttpCall()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var outbox = CreateOutbox(payload: ErpOutboxPayloads.PayloadNotGenerated);

        var result = await CreateClient(handler).SendAsync(outbox);

        handler.CallCount.Should().Be(0);
        result.IsSuccess.Should().BeFalse();
        result.ErrorType.Should().Be("Configuration");
        ErpDeliveryClassifier.Classify(result).Should().Be(ErpDeliveryOutcome.PermanentFailure);
    }

    private static ErpTransactionPostResult Failed(int status) =>
        new() { IsSuccess = false, StatusCode = status, ErrorType = "HttpStatus", ErrorMessage = $"ERP returned HTTP {status}." };

    private static ErpTransactionPostClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new FakeSecretProtector(), NullLogger<ErpTransactionPostClient>.Instance);

    private static ErpSyncOutbox CreateOutbox(string payload = """{"net_weight":960.4}""")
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
            TransactionHeadersJson = "{}",
            SnapshotCreatedAtUtc = Now
        };

        return new ErpSyncOutbox(
            10,
            "26-00010",
            5,
            ErpSyncOperationType.CompletedWeighTransaction,
            4,
            payload,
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

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(respond(request));
        }
    }
}
