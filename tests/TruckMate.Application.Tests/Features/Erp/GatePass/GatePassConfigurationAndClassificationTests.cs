using FluentAssertions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp.GatePass;

public sealed class GatePassConfigurationAndClassificationTests
{
    // ---------------------------------------------------------------- configuration validation

    [Fact]
    public void DefaultConfiguration_IsValid()
    {
        GatePassConfigurationValidator.Validate(GatePassConfiguration.Default()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://erp.example.com/api/weighbridge/v1", true)]
    [InlineData("http://127.0.0.1:8099/api", true)]
    [InlineData("", false)]
    [InlineData("erp.example.com", false)]
    [InlineData("ftp://erp.example.com", false)]
    [InlineData("https://user:secret@erp.example.com", false)]
    [InlineData("https://erp.example.com/api?key=abc", false)]
    public void BaseUrl_MustBeAPlainHttpAddress_WithoutCredentialsOrQuery(string url, bool valid)
    {
        (GatePassConfigurationValidator.ValidateBaseUrl(url) is null).Should().Be(valid);
    }

    [Fact]
    public void Validator_RejectsUnsafeEndpointPathsAndUnsupportedMethods()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Endpoints.Lookup.Path = "https://evil.example/steal";
        configuration.Endpoints.Ping.Path = "/ping?x=1";
        configuration.Endpoints.CollectionGross.Method = "DELETE";
        configuration.Endpoints.DispatchRecords.Path = "/a/../b";

        var errors = GatePassConfigurationValidator.Validate(configuration);

        errors.Should().Contain(x => x.StartsWith("Gate Pass lookup"));
        errors.Should().Contain(x => x.StartsWith("Ping"));
        errors.Should().Contain(x => x.StartsWith("Collection gross") && x.Contains("method"));
        errors.Should().Contain(x => x.StartsWith("Dispatch records"));
    }

    [Fact]
    public void Validator_RequiresTheFieldsThatKeepTareOnTheSameErpRecord()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Collection.TareRecordField = string.Empty;
        configuration.Dispatch.RecordNumberResponsePath = string.Empty;
        configuration.Collection.GrossWeightField = "bad name";

        var errors = GatePassConfigurationValidator.Validate(configuration);

        errors.Should().Contain(x => x.Contains("tare ERP record field"));
        errors.Should().Contain(x => x.Contains("Dispatch POST") && x.Contains("same ERP record"));
        errors.Should().Contain(x => x.Contains("not a valid property name"));
    }

    [Fact]
    public void Validator_RejectsDuplicatePropertyNames_AndBadFlowRules()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Collection.TareWeightField = "weight_record_no";   // same as the record field
        configuration.FlowRules.Add(new GatePassFlowRule("collection", string.Empty, GatePassDocumentKind.Collection, "SIDEWAYS"));
        configuration.FlowRules.Add(new GatePassFlowRule("x", string.Empty, "Nonsense", "IN"));

        var errors = GatePassConfigurationValidator.Validate(configuration);

        errors.Should().Contain(x => x.Contains("used for more than one value"));
        errors.Should().Contain(x => x.Contains("direction must be IN, OUT or IT"));
        errors.Should().Contain(x => x.Contains("Collection or Dispatch"));
        errors.Should().Contain(x => x.Contains("listed twice"));
    }

    [Fact]
    public void Validator_DoesNotAllowSkippingTheDispatchReadyToWeighCheck()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Get.ReadyToWeigh = string.Empty;

        GatePassConfigurationValidator.Validate(configuration)
            .Should().Contain(x => x.Contains("Ready To Weigh is required"));
    }

    [Fact]
    public void Validator_BoundsTheRetryPolicy()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Retry.MaxAttempts = 0;
        configuration.Retry.BaseDelaySeconds = 500;
        configuration.Retry.MaxDelaySeconds = 100;
        configuration.TimeoutSeconds = 1;

        var errors = GatePassConfigurationValidator.Validate(configuration);

        errors.Should().Contain(x => x.Contains("maximum attempts"));
        errors.Should().Contain(x => x.Contains("longest delay"));
        errors.Should().Contain(x => x.Contains("timeout"));
    }

    [Fact]
    public void ExpiredOrExpiringApiKeys_ProduceAReminder()
    {
        var service = new GatePassSettingsService(
            GatePassTestKit.SettingsRepository(null).Object, new FakeGatePassApiClient(), new PassThroughProtector(),
            Moq.Mock.Of<TruckMate.Application.Abstractions.Persistence.IAuditTrailRepository>(),
            Moq.Mock.Of<TruckMate.Application.Abstractions.Persistence.IUnitOfWork>(),
            GatePassTestKit.User(roleId: 1), new FixedClock(new DateTime(2026, 11, 18)));

        service.DescribeExpiry(null).Should().BeNull();
        service.DescribeExpiry(new DateTime(2027, 6, 1)).Should().BeNull();
        service.DescribeExpiry(new DateTime(2026, 12, 1)).Should().Contain("expires in 13 day");
        service.DescribeExpiry(new DateTime(2026, 11, 18)).Should().Contain("expires today");
        service.DescribeExpiry(new DateTime(2026, 11, 10)).Should().Contain("expired 8 day");
    }

    // ---------------------------------------------------------------- ERP answer classification

    private static GatePassAttemptResult Classify(
        GatePassHttpResponse response,
        ErpSyncOperationType operation = ErpSyncOperationType.GatePassGross) =>
        GatePassSyncProcessor.Classify(response, GatePassConfiguration.Default(), operation, "data.weight_record_no");

    [Fact]
    public void Success_OnGross_NeedsAndReturnsTheRecordNumber()
    {
        var result = Classify(FakeGatePassApiClient.Json(200, """{"success":true,"data":{"weight_record_no":"WR/2026/00031"}}"""));

        result.Kind.Should().Be(GatePassAttemptKind.Delivered);
        result.RecordNumber.Should().Be("WR/2026/00031");
    }

    [Fact]
    public void GrossAcceptedWithoutARecordNumber_GoesToReview_NotToSynced()
    {
        var result = Classify(FakeGatePassApiClient.Json(200, """{"success":true,"data":{}}"""));

        result.Kind.Should().Be(GatePassAttemptKind.NeedsReview);
        result.Message.Should().Contain("did not return an ERP record number");
    }

    [Fact]
    public void Success_OnTare_DoesNotNeedARecordNumber()
    {
        Classify(FakeGatePassApiClient.Json(200, """{"success":true}"""), ErpSyncOperationType.GatePassTare)
            .Kind.Should().Be(GatePassAttemptKind.Delivered);
    }

    [Fact]
    public void Http200WithSuccessFalse_IsNotTreatedAsDelivered()
    {
        var result = Classify(FakeGatePassApiClient.Json(200, """{"success":false,"error":{"code":"invalid_state","message":"nope"}}"""));

        result.Kind.Should().Be(GatePassAttemptKind.NeedsReview);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(429)]
    [InlineData(408)]
    public void TemporaryHttpErrors_AreRetried(int status)
    {
        Classify(FakeGatePassApiClient.Json(status, "{}")).Kind.Should().Be(GatePassAttemptKind.Retry);
    }

    [Fact]
    public void OfflineAndTimeouts_AreRetried()
    {
        Classify(FakeGatePassApiClient.Offline()).Kind.Should().Be(GatePassAttemptKind.Retry);
        Classify(new GatePassHttpResponse { ErrorType = "Timeout", ErrorMessage = "no answer" }).Kind.Should().Be(GatePassAttemptKind.Retry);
    }

    [Fact]
    public void RetryAfter_FromThe429_IsPassedOn()
    {
        var result = Classify(FakeGatePassApiClient.Json(429, "{}", TimeSpan.FromSeconds(90)));

        result.RetryAfter.Should().Be(TimeSpan.FromSeconds(90));
    }

    [Fact]
    public void Http409Busy_IsRetriedWithItsOwnBackoff()
    {
        var result = Classify(FakeGatePassApiClient.Json(409, """{"success":false,"error":{"code":"busy"}}"""));

        result.Kind.Should().Be(GatePassAttemptKind.RetryBusy);
    }

    [Theory]
    [InlineData("invalid_state", 409)]
    [InlineData("invalid_state", 422)]
    [InlineData("multiple_records", 409)]
    [InlineData("multiple_records", 400)]
    [InlineData("other_conflict", 409)]
    public void BusinessStateErrors_GoToReview_AndAreNeverRetriedBlindly(string code, int status)
    {
        var body = "{\"success\":false,\"error\":{\"code\":\"" + code + "\",\"message\":\"state problem\"}}";
        var result = Classify(FakeGatePassApiClient.Json(status, body));

        result.Kind.Should().Be(GatePassAttemptKind.NeedsReview);
        result.Message.Should().Contain("state problem");
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(422)]
    public void InvalidRequestsAndCredentialProblems_AreNotRetried(int status)
    {
        var result = Classify(FakeGatePassApiClient.Json(status, """{"success":false,"error":{"code":"bad_request","message":"bad"}}"""));

        result.Kind.Should().Be(GatePassAttemptKind.Failed);
    }

    [Fact]
    public void ResponseSnapshots_NeverKeepSecrets()
    {
        var result = Classify(FakeGatePassApiClient.Json(400, """{"error":{"message":"bad"},"api_key":"super-secret"}"""));

        result.ResponseSnapshot.Should().NotContain("super-secret");
    }

    // ---------------------------------------------------------------- backoff

    private static ErpSyncOutbox JobWithAttempts(int attempts)
    {
        var job = ErpSyncOutbox.CreateGatePassJob(
            1, "26-00001", ErpSyncOperationType.GatePassGross, "GP/1", 1, 11,
            "{\"a\":1}", "{}", "{}", new DateTime(2026, 11, 18), "REF-" + attempts);
        for (var i = 0; i < attempts; i++)
        {
            job.MarkProcessing(new DateTime(2026, 11, 18).AddHours(i + 1));
            if (i < attempts - 1)
            {
                job.MarkFailed(500, "x", null, new DateTime(2026, 11, 18).AddHours(i + 1));
                job.ScheduleRetry(TimeSpan.Zero, new DateTime(2026, 11, 18).AddHours(i + 1));
            }
        }

        return job;
    }

    [Fact]
    public void Backoff_GrowsExponentially_AndIsCapped()
    {
        var configuration = GatePassConfiguration.Default();   // 30 s base, 1800 s cap

        GatePassSyncProcessor.NextDelay(JobWithAttempts(1), configuration, busy: false, null).Should().Be(TimeSpan.FromSeconds(30));
        GatePassSyncProcessor.NextDelay(JobWithAttempts(2), configuration, busy: false, null).Should().Be(TimeSpan.FromSeconds(60));
        GatePassSyncProcessor.NextDelay(JobWithAttempts(4), configuration, busy: false, null).Should().Be(TimeSpan.FromSeconds(240));
        GatePassSyncProcessor.NextDelay(JobWithAttempts(10), configuration, busy: false, null).Should().Be(TimeSpan.FromSeconds(1800));
    }

    [Fact]
    public void BusyBackoff_IsShorterAndCappedSeparately()
    {
        var configuration = GatePassConfiguration.Default();   // 5 s base, 60 s cap

        GatePassSyncProcessor.NextDelay(JobWithAttempts(1), configuration, busy: true, null).Should().Be(TimeSpan.FromSeconds(5));
        GatePassSyncProcessor.NextDelay(JobWithAttempts(3), configuration, busy: true, null).Should().Be(TimeSpan.FromSeconds(20));
        GatePassSyncProcessor.NextDelay(JobWithAttempts(8), configuration, busy: true, null).Should().Be(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void RetryAfter_LongerThanTheBackoff_Wins_ButIsBoundedToOneHour()
    {
        var configuration = GatePassConfiguration.Default();

        GatePassSyncProcessor.NextDelay(JobWithAttempts(1), configuration, false, TimeSpan.FromMinutes(5)).Should().Be(TimeSpan.FromMinutes(5));
        GatePassSyncProcessor.NextDelay(JobWithAttempts(1), configuration, false, TimeSpan.FromHours(9)).Should().Be(TimeSpan.FromHours(1));
    }

    // ---------------------------------------------------------------- job state rules

    [Fact]
    public void NeedsReviewJobs_AreNeverPickedUpAutomatically_ButCanBeRetriedByAPerson()
    {
        var job = JobWithAttempts(1);
        job.MarkNeedsReview(409, "conflict", null, new DateTime(2026, 11, 18, 10, 0, 0));

        job.Status.Should().Be(ErpSyncStatus.NeedsReview);
        job.NextAttemptAtUtc.Should().BeNull();
        FluentActions.Invoking(() => job.MarkProcessing(new DateTime(2026, 11, 19)))
            .Should().Throw<InvalidOperationException>();

        job.QueueManualRetry(new DateTime(2026, 11, 19));

        job.Status.Should().Be(ErpSyncStatus.Pending);
    }

    [Fact]
    public void ConfirmDelivered_RecordsTheErpRecord_WithoutSending()
    {
        var job = JobWithAttempts(1);
        job.MarkNeedsReview(null, "existing record", null, new DateTime(2026, 11, 18, 10, 0, 0));

        job.ConfirmDeliveredByReview("WR/1", new DateTime(2026, 11, 18, 11, 0, 0));

        job.Status.Should().Be(ErpSyncStatus.Succeeded);
        job.ExternalRecordId.Should().Be("WR/1");
    }

    [Fact]
    public void ADeliveredJob_CannotChangeItsPayload()
    {
        var job = JobWithAttempts(1);
        job.MarkSucceeded(200, null, "WR/1", new DateTime(2026, 11, 18, 11, 0, 0));

        FluentActions.Invoking(() => job.SetGatePassPayload("{\"x\":1}", 2, null, DateTime.Now))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ATransaction_CannotBeRelinkedToADifferentErpRecord()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00001", "WP CA-1234", DirectionType.GR, 1, 2, null, null, null, 9000m, false, 1, null, TicketPrintMode.Split);
        transaction.AttachGatePass("GP/1", GatePassDocumentKind.Collection, "collection", null, null, null);

        transaction.SetErpRecordNumber("WR/1");
        transaction.SetErpRecordNumber("WR/1");   // same value: idempotent

        FluentActions.Invoking(() => transaction.SetErpRecordNumber("WR/2"))
            .Should().Throw<InvalidOperationException>().WithMessage("*different ERP record*");
        FluentActions.Invoking(() => transaction.AttachGatePass("GP/2", GatePassDocumentKind.Collection, null, null, null, null))
            .Should().Throw<InvalidOperationException>("a Gate Pass is attached once");
    }
}
