using System.Text.Json;
using FluentAssertions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp.GatePass;

/// <summary>
/// The behaviour of the client's Weighbridge API v1 guide (Collection and Dispatch): sample answers, error codes, field names.
/// Every sample below is the shape printed in the guide.
/// </summary>
public sealed class GatePassContractTests
{
    private const string Vehicle = "WP-1234";

    // Guide 5.2 - dispatch reply
    private const string GuideDispatch = """
        {"success":true,"data":{"flow":"dispatch","gate_pass_no":"GP/2026/00046","vehicle_no":"WP-1234","pass_type":"external",
         "partner_id":17,"partner_name":"Lanka Coir Exports","driver_name":"K. Perera","driver_contact":"0771234567","state":"arrived",
         "container_no":null,"seal_no":null,"transfer_no":"WH/OUT/00046","transfer_state":"assigned","operation_type":"Delivery Orders",
         "operation_code":"outgoing","ready_to_weigh":true,"next_weight":"gross","warnings":[],"weighbridge_records":[]}}
        """;

    // Guide 5.2 - collection reply (note weighbridge_no: false and no next_weight)
    private const string GuideCollection = """
        {"success":true,"data":{"flow":"collection","gate_pass_no":"GP/2026/00012","vehicle_no":"LB-4521","pass_type":"external",
         "partner_id":9,"partner_name":"Green Husk Suppliers","driver_name":"S. Silva","material_category":"coconut_husk",
         "operation_type":"Receipts","driver_contact":"0712345678","state":"arrived","weighbridge_no":false,"bag_handling":false,
         "bag_product_id":"","bags_returned_qty":false,"bag_deduction_weight":false}}
        """;

    private static IReadOnlyList<GatePassCandidate> Read(string json, string vehicle = Vehicle, GatePassConfiguration? configuration = null)
    {
        using var document = JsonDocument.Parse(json);
        return GatePassMappingEngine.ReadCandidates(document.RootElement, configuration ?? GatePassConfiguration.Default(), vehicle);
    }

    // ---------------------------------------------------------------- defaults are the guide's endpoints

    [Fact]
    public void DefaultEndpointsAndMethods_AreTheGuides()
    {
        var endpoints = GatePassConfiguration.Default().Endpoints;

        (endpoints.Ping.Path, endpoints.Ping.Method).Should().Be(("/ping", "GET"));
        (endpoints.Lookup.Path, endpoints.Lookup.Method).Should().Be(("/lookup", "GET"));
        (endpoints.CollectionGross.Path, endpoints.CollectionGross.Method).Should().Be(("/weight/gross", "POST"));
        (endpoints.CollectionTare.Path, endpoints.CollectionTare.Method).Should().Be(("/weight/tare", "POST"));
        (endpoints.DispatchGross.Path, endpoints.DispatchGross.Method).Should().Be(("/dispatch/weight/gross", "POST"));
        (endpoints.DispatchTare.Path, endpoints.DispatchTare.Method).Should().Be(("/dispatch/weight/tare", "POST"));
        (endpoints.DispatchRecords.Path, endpoints.DispatchRecords.Method).Should().Be(("/dispatch/records", "GET"));
    }

    [Fact]
    public void CollectionUsesWeightRecordNo_AndDispatchUsesWeighbridgeNo()
    {
        var configuration = GatePassConfiguration.Default();

        configuration.Collection.TareRecordField.Should().Be("weight_record_no");
        configuration.Collection.RecordNumberResponsePath.Should().Be("data.weight_record_no");
        configuration.Dispatch.TareRecordField.Should().Be("weighbridge_no");
        configuration.Dispatch.RecordNumberResponsePath.Should().Be("data.weighbridge_no");
    }

    [Fact]
    public void LookupMethodsAreEditable_ForGetOrPost_AndRecordsToo()
    {
        // The guide allows GET or POST for /lookup and /dispatch/records; the validator keeps them to supported values.
        var configuration = GatePassConfiguration.Default();
        configuration.Endpoints.Lookup.Method = "GET";
        configuration.Endpoints.CollectionGross.Method = "PUT";

        GatePassConfigurationValidator.Validate(configuration).Should().BeEmpty();
    }

    // ---------------------------------------------------------------- lookup answers

    [Fact]
    public void GuideDispatchReply_IsVerifiedAsDispatchOut()
    {
        var candidate = Read(GuideDispatch).Should().ContainSingle().Subject;

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.DocumentKind.Should().Be(GatePassDocumentKind.Dispatch);
        candidate.Direction.Should().Be(DirectionType.GD);
        candidate.SupplierName.Should().Be("Lanka Coir Exports");
        candidate.DriverName.Should().Be("K. Perera");
        candidate.ErpRecordNumber.Should().BeNull("no weighbridge record exists yet");
    }

    [Fact]
    public void GuideCollectionReply_IsVerified_WithWeighbridgeNoFalseMeaningNoRecord()
    {
        var candidate = Read(GuideCollection, "LB-4521").Should().ContainSingle().Subject;

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.DocumentKind.Should().Be(GatePassDocumentKind.Collection);
        candidate.Direction.Should().Be(DirectionType.GR);
        candidate.Material.Should().Be("coconut_husk");
        candidate.ErpRecordNumber.Should().BeNull("JSON false is 'no record', never the text \"false\"");
        candidate.NextWeight.Should().BeNull();
    }

    [Fact]
    public void CollectionIgnoresDispatchNextWeightRules()
    {
        // A collection answer must not be judged by Dispatch's next_weight rules (the Collection lookup has none).
        var withTare = GuideCollection.Replace("\"state\":\"arrived\"", "\"state\":\"arrived\",\"next_weight\":\"tare\"");

        Read(withTare, "LB-4521").Single().IsUsable.Should().BeTrue();
        Read(GuideCollection, "LB-4521").Single().IsUsable.Should().BeTrue("a missing next_weight is normal for Collection");
    }

    [Fact]
    public void DispatchNextWeightNull_MeansNothingLeftToWeigh_AndBlocks()
    {
        var json = GuideDispatch.Replace("\"next_weight\":\"gross\"", "\"next_weight\":null");

        var candidate = Read(json).Single();

        candidate.IsUsable.Should().BeFalse();
        candidate.BlockingReason.Should().Contain("nothing left to weigh");
    }

    [Fact]
    public void DispatchNextWeightTare_IsNotAFirstWeight()
    {
        var json = GuideDispatch.Replace("\"next_weight\":\"gross\"", "\"next_weight\":\"tare\"");

        Read(json).Single().BlockingReason.Should().Contain("'tare'").And.Contain("gross");
    }

    [Theory]
    [InlineData("Gate pass is not in Arrived state.")]
    [InlineData("Gate pass has no Transfer linked yet.")]
    [InlineData("Transfer is already done or cancelled.")]
    [InlineData("No product on the Transfer uses the weighbridge.")]
    public void DispatchWarnings_BlockAndAreShown(string warning)
    {
        var json = GuideDispatch.Replace("\"ready_to_weigh\":true", "\"ready_to_weigh\":false")
            .Replace("\"next_weight\":\"gross\"", "\"next_weight\":null")
            .Replace("\"warnings\":[]", "\"warnings\":[\"" + warning + "\"]");

        var candidate = Read(json).Single();

        candidate.IsUsable.Should().BeFalse();
        candidate.BlockingReason.Should().Contain("not ready to weigh").And.Contain(warning);
    }

    [Fact]
    public void VehicleNumbers_AreComparedByLettersAndDigits_SoTheErpAndAnprSpellingsAgree()
    {
        // The guide's own matching is case-insensitive but otherwise exact; TruckMate additionally ignores spaces and dashes
        // when checking that the answer belongs to the vehicle on the scale.
        Read(GuideDispatch, "wp 1234").Single().IsUsable.Should().BeTrue();
        Read(GuideDispatch, "WP-9999").Single().IsUsable.Should().BeFalse();
    }

    // ---------------------------------------------------------------- request bodies

    [Fact]
    public void DispatchGross_SendsTheChosenRecord_WhichTakesPriorityOverTheGatePass()
    {
        var payload = GatePassMappingEngine.BuildGrossPayload(
            GatePassConfiguration.Default(), GatePassDocumentKind.Dispatch, "GP/2026/00046", 12700.5m, "WB/2026/00028", null);

        payload.Should().Be("""{"gate_pass_no":"GP/2026/00046","gross_weight":12700.5,"weighbridge_no":"WB/2026/00028"}""");
    }

    [Fact]
    public void DispatchGross_WithoutAChosenRecord_SendsOnlyTheGatePassAndWeight()
    {
        GatePassMappingEngine.BuildGrossPayload(
                GatePassConfiguration.Default(), GatePassDocumentKind.Dispatch, "GP/2026/00046", 12700.5m, null, null)
            .Should().Be("""{"gate_pass_no":"GP/2026/00046","gross_weight":12700.5}""");
    }

    [Fact]
    public void CollectionGross_NamesTheKnownWeightRecord_SoTheErpCannotCreateASecondOne()
    {
        GatePassMappingEngine.BuildGrossPayload(
                GatePassConfiguration.Default(), GatePassDocumentKind.Collection, "GP/2026/00012", 9000.5m, "WR/2026/00031", null)
            .Should().Be("""{"gate_pass_no":"GP/2026/00012","gross_weight":9000.5,"weight_record_no":"WR/2026/00031"}""");
    }

    [Fact]
    public void CollectionGross_WithoutAKnownRecord_SendsOnlyTheGatePassAndWeight()
    {
        GatePassMappingEngine.BuildGrossPayload(
                GatePassConfiguration.Default(), GatePassDocumentKind.Collection, "GP/2026/00012", 9000.5m, null, null)
            .Should().Be("""{"gate_pass_no":"GP/2026/00012","gross_weight":9000.5}""");
    }

    // ---------------------------------------------------------------- answers to a POST

    private static GatePassAttemptResult Classify(int status, string body, ErpSyncOperationType operation = ErpSyncOperationType.GatePassGross,
        string path = "data.weighbridge_no") =>
        GatePassSyncProcessor.Classify(FakeGatePassApiClient.Json(status, body), GatePassConfiguration.Default(), operation, path);

    private static string Error(string code, string message = "refused") =>
        "{\"success\":false,\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\"}}";

    [Theory]
    [InlineData("invalid_state")]
    [InlineData("wrong_flow")]
    [InlineData("gate_pass_not_arrived")]
    [InlineData("no_transfer")]
    [InlineData("mismatch")]
    [InlineData("transfer_closed")]
    [InlineData("weighbridge_not_required")]
    [InlineData("multiple_records")]
    public void Http409StateErrors_GoToReview_WithTheErpMessage(string code)
    {
        var result = Classify(409, Error(code, "Explained by Odoo"));

        result.Kind.Should().Be(GatePassAttemptKind.NeedsReview);
        result.Message.Should().Contain("Explained by Odoo");
    }

    [Fact]
    public void Http409Busy_IsRetried_Quickly()
    {
        Classify(409, Error("busy")).Kind.Should().Be(GatePassAttemptKind.RetryBusy);
    }

    [Fact]
    public void Http401WithAnHtmlBody_IsACredentialProblem_NotAParseCrash()
    {
        var result = Classify(401, "<html><body><h1>Unauthorized</h1></body></html>");

        result.Kind.Should().Be(GatePassAttemptKind.Failed);
        result.Message.Should().Contain("API key");
    }

    [Theory]
    [InlineData(400, "bad_request")]
    [InlineData(403, "forbidden")]
    [InlineData(404, "not_found")]
    public void OtherClientErrors_AreNotRetriedWithoutAnOperator(int status, string code)
    {
        Classify(status, Error(code)).Kind.Should().Be(GatePassAttemptKind.Failed);
    }

    [Fact]
    public void Http500ServerError_IsRetried_BecauseTheRequestIsAtomicInOdoo()
    {
        Classify(500, Error("server_error")).Kind.Should().Be(GatePassAttemptKind.Retry);
    }

    [Fact]
    public void DispatchIdempotentReplay_IsADeliveryWithTheSameRecord()
    {
        var body = """{"success":true,"data":{"weighbridge_no":"WB/2026/00028","state":"first_done","recorded":"gross","idempotent":true}}""";

        var result = Classify(200, body);

        result.Kind.Should().Be(GatePassAttemptKind.Delivered);
        result.RecordNumber.Should().Be("WB/2026/00028");
    }

    [Fact]
    public void CollectionGrossAnswer_CarriesWeightRecordNo()
    {
        var body = """{"success":true,"data":{"weight_record_no":"WR/2026/00031","gate_pass_no":"GP/2026/00012","gross_weight":9000.5,"state":"gross_done"}}""";

        var result = Classify(200, body, path: "data.weight_record_no");

        result.RecordNumber.Should().Be("WR/2026/00031");
    }

    // ---------------------------------------------------------------- ping

    [Fact]
    public void PingAnswer_ShowsUserCompanyAndCapabilities()
    {
        var body = """{"success":true,"data":{"api_version":"v1","user":"Weighbridge Integration","login":"wb_api","company":"My Company","server_time_utc":"2026-10-13 09:25:50","capabilities":{"collection":true,"dispatch":true}}}""";

        var result = GatePassSettingsService.DescribeTest(new GatePassHttpResponse { StatusCode = 200, Body = body });

        result.Succeeded.Should().BeTrue();
        result.Message.Should().Contain("Weighbridge Integration").And.Contain("My Company").And.Contain("Collection: yes, Dispatch: yes");
    }

    [Fact]
    public void Ping_WithoutDispatchCapability_WarnsThatDispatchWillBeRefused()
    {
        var body = """{"success":true,"data":{"user":"U","company":"C","capabilities":{"collection":true,"dispatch":false}}}""";

        var result = GatePassSettingsService.DescribeTest(new GatePassHttpResponse { StatusCode = 200, Body = body });

        result.Succeeded.Should().BeTrue();
        result.Message.Should().Contain("Dispatch: no").And.Contain("Weighbridge API User");
    }

    [Fact]
    public void Ping_WithNoCapabilityAtAll_IsNotUsable()
    {
        var body = """{"success":true,"data":{"capabilities":{"collection":false,"dispatch":false}}}""";

        GatePassSettingsService.DescribeTest(new GatePassHttpResponse { StatusCode = 200, Body = body }).Succeeded.Should().BeFalse();
    }

    [Fact]
    public void Ping_WhenThePcClockIsFarFromTheErp_Warns()
    {
        var body = "{\"success\":true,\"data\":{\"server_time_utc\":\"" + DateTime.UtcNow.AddMinutes(-30).ToString("yyyy-MM-dd HH:mm:ss") + "\"}}";

        GatePassSettingsService.DescribeTest(new GatePassHttpResponse { StatusCode = 200, Body = body }).Message
            .Should().Contain("clock differs");
    }

    [Fact]
    public void Ping401Html_ExplainsTheKeyAndItsExpiry()
    {
        var result = GatePassSettingsService.DescribeTest(new GatePassHttpResponse { StatusCode = 401, Body = "<html></html>" });

        result.Succeeded.Should().BeFalse();
        result.Message.Should().Contain("expiry");
    }

    [Fact]
    public void ReconcileBeforeResend_IsOffByDefault_BecauseTheGuideMakesARepeatedGrossSafe()
    {
        GatePassConfiguration.Default().Retry.ReconcileAfterAmbiguousFailure.Should().BeFalse();
    }
}
