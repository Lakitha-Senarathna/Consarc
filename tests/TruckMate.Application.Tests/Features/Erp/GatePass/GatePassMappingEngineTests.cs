using System.Text.Json;
using FluentAssertions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp.GatePass;

public sealed class GatePassMappingEngineTests
{
    private const string Vehicle = "WP CA-1234";

    internal const string CollectionJson = """
        {"success":true,"data":{"vehicle_no":"WP CA-1234","gate_pass_no":"GP/2026/00012","driver_name":"K. Perera",
         "partner_name":"ABC Traders","material_category":"Cinnamon","flow":"collection","operation_code":"incoming"}}
        """;

    internal const string DispatchJson = """
        {"success":true,"data":{"vehicle_no":"WP CA-1234","gate_pass_no":"GP/2026/00046","driver_name":"N. Silva",
         "partner_name":"Customer One","material_category":"Pepper","flow":"dispatch","operation_code":"outgoing",
         "ready_to_weigh":true,"next_weight":"gross","warnings":[]}}
        """;

    private static IReadOnlyList<GatePassCandidate> Read(string json, GatePassConfiguration? configuration = null, string vehicle = Vehicle)
    {
        using var document = JsonDocument.Parse(json);
        return GatePassMappingEngine.ReadCandidates(document.RootElement, configuration ?? GatePassConfiguration.Default(), vehicle);
    }

    [Fact]
    public void Collection_ReadsAllDefaultFields_AndMapsToIn()
    {
        var candidate = Read(CollectionJson).Should().ContainSingle().Subject;

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.GatePassNumber.Should().Be("GP/2026/00012");
        candidate.VehicleNumber.Should().Be("WP CA-1234");
        candidate.DriverName.Should().Be("K. Perera");
        candidate.SupplierName.Should().Be("ABC Traders");
        candidate.Material.Should().Be("Cinnamon");
        candidate.ErpFlow.Should().Be("collection");
        candidate.DocumentKind.Should().Be(GatePassDocumentKind.Collection);
        candidate.Direction.Should().Be(DirectionType.GR);
        candidate.NextWeight.Should().BeNull("collection responses carry no next_weight");
    }

    [Fact]
    public void Dispatch_Outgoing_MapsToOut_AndRequiresReadyToWeigh()
    {
        var candidate = Read(DispatchJson).Should().ContainSingle().Subject;

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.DocumentKind.Should().Be(GatePassDocumentKind.Dispatch);
        candidate.Direction.Should().Be(DirectionType.GD);
        candidate.ReadyToWeigh.Should().BeTrue();
        candidate.NextWeight.Should().Be("gross");
    }

    [Fact]
    public void Dispatch_NotReady_IsBlocked_AndShowsTheErpWarnings()
    {
        var json = DispatchJson.Replace("\"ready_to_weigh\":true", "\"ready_to_weigh\":false")
            .Replace("\"warnings\":[]", "\"warnings\":[\"Vehicle has not been marked Arrived.\"]");

        var candidate = Read(json).Single();

        candidate.IsUsable.Should().BeFalse();
        candidate.BlockingReason.Should().Contain("not ready to weigh").And.Contain("marked Arrived");
    }

    [Fact]
    public void Dispatch_WithoutReadyToWeighInTheResponse_IsBlocked()
    {
        var json = DispatchJson.Replace("\"ready_to_weigh\":true,", string.Empty);

        Read(json).Single().BlockingReason.Should().Contain("did not state whether");
    }

    [Fact]
    public void NextWeightOtherThanGross_IsBlocked_NotSilentlyReversed()
    {
        var json = DispatchJson.Replace("\"next_weight\":\"gross\"", "\"next_weight\":\"tare\"");

        var candidate = Read(json).Single();

        candidate.IsUsable.Should().BeFalse();
        candidate.BlockingReason.Should().Contain("'tare'").And.Contain("gross");
    }

    [Fact]
    public void InternalTransfer_WithoutAConfiguredRule_IsBlocked_AndTheDirectionIsNeverGuessed()
    {
        var json = DispatchJson.Replace("\"outgoing\"", "\"internal_transfer\"");

        var candidate = Read(json).Single();

        candidate.IsUsable.Should().BeFalse();
        candidate.Direction.Should().BeNull();
        candidate.BlockingReason.Should().Contain("No IN/OUT mapping").And.Contain("internal_transfer");
    }

    [Fact]
    public void InternalTransfer_WithAConfiguredRule_MapsToInternalTransfer()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.FlowRules.Add(new GatePassFlowRule("dispatch", "internal_transfer", GatePassDocumentKind.Dispatch, "IT"));
        var json = DispatchJson.Replace("\"outgoing\"", "\"internal_transfer\"");

        var candidate = Read(json, configuration).Single();

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.Direction.Should().Be(DirectionType.IT);
    }

    [Fact]
    public void MostSpecificFlowRuleWins_OverTheGenericOne()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.FlowRules.Add(new GatePassFlowRule("collection", "return", GatePassDocumentKind.Collection, "OUT"));

        GatePassMappingEngine.ResolveRule(configuration, "Collection", "RETURN")!.Direction.Should().Be("OUT");
        GatePassMappingEngine.ResolveRule(configuration, "collection", "incoming")!.Direction.Should().Be("IN");
        GatePassMappingEngine.ResolveRule(configuration, "unknown", null).Should().BeNull();
    }

    [Fact]
    public void GatePassBelongingToAnotherVehicle_IsBlocked()
    {
        var candidate = Read(CollectionJson, vehicle: "WP XY-9999").Single();

        candidate.IsUsable.Should().BeFalse();
        candidate.BlockingReason.Should().Contain("belongs to vehicle WP CA-1234").And.Contain("WP XY-9999");
    }

    [Fact]
    public void VehicleComparison_IgnoresSpacesAndDashes()
    {
        Read(CollectionJson, vehicle: "wpca1234").Single().IsUsable.Should().BeTrue();
    }

    [Fact]
    public void ResponseWithoutVehicleOrGatePass_IsBlocked()
    {
        Read("""{"data":{"gate_pass_no":"GP/1","flow":"collection"}}""").Single().BlockingReason
            .Should().Contain("does not state the vehicle");
        Read("""{"data":{"vehicle_no":"WP CA-1234","flow":"collection"}}""").Single().BlockingReason
            .Should().Contain("did not return a Gate Pass number");
    }

    [Fact]
    public void MissingDriverSupplierMaterial_AreOptional_AndRemainEmptyForManualEntry()
    {
        var json = """{"data":{"vehicle_no":"WP CA-1234","gate_pass_no":"GP/1","flow":"collection"}}""";

        var candidate = Read(json).Single();

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.DriverName.Should().BeNull();
        candidate.SupplierName.Should().BeNull();
        candidate.Material.Should().BeNull();
    }

    [Fact]
    public void AllowedStates_WhenConfigured_BlockOtherStates()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Get.State = "data.state";
        configuration.Get.AllowedStates = new List<string> { "approved" };
        var json = """{"data":{"vehicle_no":"WP CA-1234","gate_pass_no":"GP/1","flow":"collection","state":"draft"}}""";

        Read(json, configuration).Single().BlockingReason.Should().Contain("state 'draft'");
        Read(json.Replace("draft", "approved"), configuration).Single().IsUsable.Should().BeTrue();
    }

    // Weighbridge API 5.2: several open dispatch records -> next_weight "select_record" and the records listed in weighbridge_records.
    internal const string SelectRecordJson = """
        {"success":true,"data":{"flow":"dispatch","gate_pass_no":"GP/2026/00046","vehicle_no":"WP CA-1234","partner_name":"Lanka Coir Exports",
         "driver_name":"K. Perera","operation_code":"outgoing","state":"arrived","ready_to_weigh":true,"next_weight":"select_record","warnings":[],
         "weighbridge_records":[
           {"weighbridge_no":"WB/2026/00027","state":"draft","gross_weight":null},
           {"weighbridge_no":"WB/2026/00028","state":"draft","gross_weight":null},
           {"weighbridge_no":"WB/2026/00026","state":"first_done","gross_weight":12700.5}]}}
        """;

    [Fact]
    public void SelectRecord_ListsTheOpenRecords_AndOnlyDraftsCanTakeAFirstWeight()
    {
        var candidates = Read(SelectRecordJson);

        candidates.Should().HaveCount(3);
        candidates.Select(x => x.ErpRecordNumber).Should().Equal("WB/2026/00027", "WB/2026/00028", "WB/2026/00026");
        candidates.Should().OnlyContain(x => x.GatePassNumber == "GP/2026/00046" && x.Direction == DirectionType.GD);
        candidates[0].IsUsable.Should().BeTrue(candidates[0].BlockingReason);
        candidates[1].IsUsable.Should().BeTrue();
        candidates[2].IsUsable.Should().BeFalse();
        candidates[2].BlockingReason.Should().Contain("first_done").And.Contain("cannot take a first weight");
    }

    [Fact]
    public void SelectRecord_WhenThePassIsNotReady_BlocksEveryRecord()
    {
        var json = SelectRecordJson.Replace("\"ready_to_weigh\":true", "\"ready_to_weigh\":false")
            .Replace("\"warnings\":[]", "\"warnings\":[\"Gate pass is not in Arrived state.\"]");

        Read(json).Should().OnlyContain(x => !x.IsUsable && x.BlockingReason!.Contains("not in Arrived state"));
    }
    [Fact]
    public void DynamicGetMapping_ReadsRenamedPaths_WithoutCodeChanges()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Get.VehicleNumber = "result.truck.plate";
        configuration.Get.GatePassNumber = "result.pass.number";
        configuration.Get.ErpFlow = "result.pass.kind";
        configuration.Get.DriverName = "result.driver[0].name";
        configuration.Get.SupplierName = "result.party";
        configuration.Get.Material = string.Empty;
        configuration.Get.OperationCode = string.Empty;
        configuration.Get.RootPath = string.Empty;
        configuration.Get.RecordsPath = string.Empty;
        var json = """
            {"result":{"truck":{"plate":"WP CA-1234"},"pass":{"number":"P-77","kind":"collection"},
             "driver":[{"name":"First"},{"name":"Second"}],"party":"Renamed Partner"}}
            """;

        var candidate = Read(json, configuration).Single();

        candidate.IsUsable.Should().BeTrue(candidate.BlockingReason);
        candidate.GatePassNumber.Should().Be("P-77");
        candidate.DriverName.Should().Be("First");
        candidate.SupplierName.Should().Be("Renamed Partner");
        candidate.Material.Should().BeNull();
    }

    // ---------------------------------------------------------------- POST payloads

    [Fact]
    public void CollectionGross_DefaultPayload_IsGatePassAndGrossWeightOnly()
    {
        var payload = GatePassMappingEngine.BuildGrossPayload(
            GatePassConfiguration.Default(), GatePassDocumentKind.Collection, "GP/2026/00012", 9000.5m, null, null);

        payload.Should().Be("""{"gate_pass_no":"GP/2026/00012","gross_weight":9000.5}""");
    }

    [Fact]
    public void CollectionTare_DefaultPayload_ReferencesTheErpRecord()
    {
        var payload = GatePassMappingEngine.BuildTarePayload(
            GatePassConfiguration.Default(), GatePassDocumentKind.Collection, "WR/2026/00031", 4000.0m, "GP/2026/00012", null);

        payload.Should().Be("""{"weight_record_no":"WR/2026/00031","tare_weight":4000}""");
    }

    [Fact]
    public void DispatchPayloads_UseTheDispatchFieldNames()
    {
        var configuration = GatePassConfiguration.Default();

        GatePassMappingEngine.BuildGrossPayload(configuration, GatePassDocumentKind.Dispatch, "GP/2026/00046", 12700.5m, null, null)
            .Should().Be("""{"gate_pass_no":"GP/2026/00046","gross_weight":12700.5}""");
        GatePassMappingEngine.BuildTarePayload(configuration, GatePassDocumentKind.Dispatch, "WB/2026/00028", 12000.0m, null, null)
            .Should().Be("""{"weighbridge_no":"WB/2026/00028","tare_weight":12000}""");
    }

    [Fact]
    public void Payload_NeverContainsDriverSupplierMaterialOrRemarks()
    {
        var configuration = GatePassConfiguration.Default();
        var gross = GatePassMappingEngine.BuildGrossPayload(configuration, GatePassDocumentKind.Collection, "GP/1", 100m, "WR/1", DateTime.Now);
        var tare = GatePassMappingEngine.BuildTarePayload(configuration, GatePassDocumentKind.Collection, "WR/1", 50m, "GP/1", DateTime.Now);

        foreach (var payload in new[] { gross, tare })
        {
            payload.Should().NotContainEquivalentOf("driver").And.NotContainEquivalentOf("supplier")
                .And.NotContainEquivalentOf("material").And.NotContainEquivalentOf("remark");
        }
    }

    [Fact]
    public void OptionalFields_AreSentOnlyWhenConfigured_WithIso8601Timestamps()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Collection.GrossTimestampField = "gross_datetime";
        configuration.Collection.GrossRecordField = "record_ref";
        configuration.Collection.TareTimestampField = "tare_datetime";
        var at = new DateTime(2026, 11, 18, 9, 30, 0);

        var gross = GatePassMappingEngine.BuildGrossPayload(configuration, GatePassDocumentKind.Collection, "GP/1", 100m, "WR/9", at);
        var tare = GatePassMappingEngine.BuildTarePayload(configuration, GatePassDocumentKind.Collection, "WR/9", 40m, null, at);

        using var grossDocument = JsonDocument.Parse(gross);
        grossDocument.RootElement.GetProperty("record_ref").GetString().Should().Be("WR/9");
        grossDocument.RootElement.GetProperty("gross_datetime").GetString()
            .Should().MatchRegex(@"^2026-11-18T09:30:00[+-]\d\d:\d\d$");
        using var tareDocument = JsonDocument.Parse(tare);
        tareDocument.RootElement.GetProperty("tare_datetime").GetString().Should().StartWith("2026-11-18T09:30:00");
    }

    [Fact]
    public void DynamicPostMapping_UsesRenamedProperties()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Collection.GrossGatePassField = "pass";
        configuration.Collection.GrossWeightField = "gross_kg";
        configuration.Collection.TareRecordField = "record";
        configuration.Collection.TareWeightField = "tare_kg";

        GatePassMappingEngine.BuildGrossPayload(configuration, GatePassDocumentKind.Collection, "GP/1", 100m, null, null)
            .Should().Be("""{"pass":"GP/1","gross_kg":100}""");
        GatePassMappingEngine.BuildTarePayload(configuration, GatePassDocumentKind.Collection, "WR/1", 40m, null, null)
            .Should().Be("""{"record":"WR/1","tare_kg":40}""");
    }

    [Fact]
    public void Weights_AreRoundedToTwoDecimals_AndUseInvariantCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new global::System.Globalization.CultureInfo("de-DE");
            GatePassMappingEngine.BuildGrossPayload(
                    GatePassConfiguration.Default(), GatePassDocumentKind.Collection, "GP/1", 1234.5678m, null, null)
                .Should().Be("""{"gate_pass_no":"GP/1","gross_weight":1234.57}""");
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    // ---------------------------------------------------------------- errors, records, preview

    [Fact]
    public void ErrorCodeAndMessage_AreReadFromTheConfiguredPaths()
    {
        using var document = JsonDocument.Parse("""{"success":false,"error":{"code":"invalid_state","message":"Not arrived"}}""");

        var (code, message) = GatePassMappingEngine.ReadError(document.RootElement, GatePassConfiguration.Default());

        code.Should().Be("invalid_state");
        message.Should().Be("Not arrived");
        GatePassMappingEngine.BodyReportsFailure(document.RootElement, GatePassConfiguration.Default()).Should().BeTrue();
    }

    [Fact]
    public void RecordNumber_IsReadFromTheConfiguredResponsePath()
    {
        using var document = JsonDocument.Parse("""{"success":true,"data":{"weight_record_no":"WR/2026/00031"}}""");

        GatePassMappingEngine.ReadRecordNumber(document.RootElement, "data.weight_record_no").Should().Be("WR/2026/00031");
        GatePassMappingEngine.ReadRecordNumber(document.RootElement, "data.missing").Should().BeNull();
    }

    [Fact]
    public void Preview_ReportsExtractedFields_Payloads_AndMissingPaths()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Get.GatePassNumber = "data.gate_pass_number";   // wrong path on purpose

        var preview = GatePassMappingEngine.Preview(configuration, CollectionJson, Vehicle);

        preview.Fields.Single(x => x.Name == "Vehicle Number").Status.Should().Be("Found");
        preview.Fields.Single(x => x.Name == "Gate Pass Number").Status.Should().Be("Missing");
        preview.Problems.Should().Contain(x => x.Contains("data.gate_pass_number"));
        preview.Fields.Single(x => x.Name == "State").Status.Should().Be("Not mapped");
    }

    [Fact]
    public void Preview_WithAValidMapping_GeneratesGrossAndTarePayloads()
    {
        var preview = GatePassMappingEngine.Preview(GatePassConfiguration.Default(), CollectionJson, Vehicle);

        preview.Problems.Should().BeEmpty();
        preview.GrossPayload.Should().Contain("\"gate_pass_no\":\"GP/2026/00012\"").And.Contain("\"gross_weight\":9000.5");
        preview.TarePayload.Should().Contain("\"weight_record_no\"").And.Contain("\"tare_weight\":4000");
    }

    [Fact]
    public void Preview_WithInvalidJson_ExplainsTheProblem()
    {
        var preview = GatePassMappingEngine.Preview(GatePassConfiguration.Default(), "{not json", Vehicle);

        preview.Problems.Should().Contain(x => x.Contains("not valid JSON"));
    }

    // ---------------------------------------------------------------- JSON path and configuration safety

    [Theory]
    [InlineData("data.vehicle_no", true)]
    [InlineData("data.records[0].id", true)]
    [InlineData("a-b.c_d", true)]
    [InlineData("", false)]
    [InlineData("data..x", false)]
    [InlineData("data.*", false)]
    [InlineData("data[?(@.x==1)]", false)]
    [InlineData("data.x; drop", false)]
    [InlineData("$.data", false)]
    public void JsonPath_AcceptsOnlyPlainPaths(string path, bool valid)
    {
        GatePassJsonPath.IsValid(path).Should().Be(valid);
    }

    [Fact]
    public void Configuration_RoundTripsThroughJson()
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Collection.TareWeightField = "tare_kg";
        configuration.FlowRules.Add(new GatePassFlowRule("dispatch", "internal_transfer", GatePassDocumentKind.Dispatch, "IT"));

        var copy = GatePassConfiguration.FromJson(configuration.ToJson());

        copy.Collection.TareWeightField.Should().Be("tare_kg");
        copy.FlowRules.Should().HaveCount(3);
        GatePassConfigurationValidator.Validate(copy).Should().BeEmpty();
    }
}
