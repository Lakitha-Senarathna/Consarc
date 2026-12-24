using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using TruckMate.Application.Features.Erp.GatePass;

namespace TruckMate.Application.Tests.Features.Erp.GatePass;

/// <summary>
/// A configuration saved by an earlier build (mapping schema 1) must keep working: values still equal to the old defaults are
/// moved to the Weighbridge API v1 guide's names, anything the customer edited is left alone, and a path that is simply
/// invalid is reported by the validator instead of being guessed.
/// </summary>
public sealed class GatePassConfigurationMigrationTests
{
    /// <summary>The document an earlier build stored: no schemaVersion, the old dispatch list path, no record fields.</summary>
    private static JsonObject OldDocument(Action<GatePassConfiguration>? customize = null)
    {
        var configuration = GatePassConfiguration.Default();
        configuration.Get.RecordsPath = "data.records";
        configuration.Get.RecordItemNumberPath = string.Empty;
        configuration.Get.RecordItemStatePath = string.Empty;
        configuration.Get.SelectableRecordStates = new List<string>();
        configuration.Collection.GrossRecordField = string.Empty;
        configuration.Dispatch.GrossRecordField = string.Empty;
        configuration.Responses.InvalidStateCodes = new List<string> { "invalid_state" };
        configuration.LookupGatePassParameter = string.Empty;
        customize?.Invoke(configuration);

        var node = JsonNode.Parse(configuration.ToJson())!.AsObject();
        node.Remove(nameof(GatePassConfiguration.SchemaVersion));
        return node;
    }

    private static string Json(JsonObject node) => node.ToJsonString();

    [Fact]
    public void AnOldDocument_IsUpgradedToTheGuideNames()
    {
        var configuration = GatePassConfiguration.FromJson(Json(OldDocument()), out var notes);

        configuration.SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
        configuration.Get.RecordsPath.Should().Be("data.weighbridge_records");
        configuration.Get.RecordItemNumberPath.Should().Be("weighbridge_no");
        configuration.Get.RecordItemStatePath.Should().Be("state");
        configuration.Get.SelectableRecordStates.Should().Equal("draft");
        configuration.Collection.GrossRecordField.Should().Be("weight_record_no");
        configuration.Dispatch.GrossRecordField.Should().Be("weighbridge_no");
        configuration.LookupGatePassParameter.Should().Be("gate_pass_no");
        configuration.Responses.InvalidStateCodes.Should().Contain(
            new[] { "invalid_state", "wrong_flow", "gate_pass_not_arrived", "no_transfer", "mismatch", "transfer_closed", "weighbridge_not_required" });
        notes.Should().NotBeEmpty();
        GatePassConfigurationValidator.Validate(configuration).Should().BeEmpty("the upgraded configuration is valid");
    }

    [Fact]
    public void TheUpgrade_NeverTouchesValuesTheCustomerChanged()
    {
        var node = OldDocument(c =>
        {
            c.Get.RecordsPath = "data.my_custom_records";
            c.Collection.GrossRecordField = "my_record";
            c.Dispatch.GrossRecordField = "my_dispatch_record";
            c.Responses.InvalidStateCodes = new List<string> { "invalid_state", "custom_refusal" };
            c.Get.VehicleNumber = "data.plate";
            c.Collection.GrossWeightField = "gross_kg";
            c.Dispatch.TareWeightField = "tare_kg";
            c.Endpoints.CollectionGross = new GatePassEndpoint("/custom/gross", "POST");
            c.TimeoutSeconds = 45;
            c.Retry.MaxAttempts = 3;
            c.FlowRules = new List<GatePassFlowRule> { new("inbound", string.Empty, GatePassDocumentKind.Collection, "IN") };
            c.LookupGatePassParameter = "pass";
        });

        var configuration = GatePassConfiguration.FromJson(Json(node));

        configuration.Get.RecordsPath.Should().Be("data.my_custom_records");
        configuration.Collection.GrossRecordField.Should().Be("my_record");
        configuration.Dispatch.GrossRecordField.Should().Be("my_dispatch_record");
        configuration.Responses.InvalidStateCodes.Should().Equal("invalid_state", "custom_refusal");
        configuration.Get.VehicleNumber.Should().Be("data.plate");
        configuration.Collection.GrossWeightField.Should().Be("gross_kg");
        configuration.Dispatch.TareWeightField.Should().Be("tare_kg");
        configuration.Endpoints.CollectionGross.Path.Should().Be("/custom/gross");
        configuration.TimeoutSeconds.Should().Be(45);
        configuration.Retry.MaxAttempts.Should().Be(3);
        configuration.FlowRules.Should().ContainSingle().Which.Flow.Should().Be("inbound");
        configuration.LookupGatePassParameter.Should().Be("pass");
        configuration.SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
    }

    [Fact]
    public void AnInvalidPath_IsNotGuessed_ButReportedByTheValidator()
    {
        var node = OldDocument(c => c.Get.RecordsPath = "data..records");

        var configuration = GatePassConfiguration.FromJson(Json(node));

        configuration.Get.RecordsPath.Should().Be("data..records", "a broken path is never rewritten on a guess");
        GatePassConfigurationValidator.Validate(configuration)
            .Should().ContainSingle(x => x.Contains("Records path") && x.Contains("not a valid JSON path"));
    }

    [Fact]
    public void ACurrentDocument_IsNotChanged_AndReportsNothing()
    {
        var current = GatePassConfiguration.Default();
        current.Get.RecordsPath = "data.records";   // deliberately different: a schema-2 document is never rewritten

        var loaded = GatePassConfiguration.FromJson(current.ToJson(), out var notes);

        notes.Should().BeEmpty();
        loaded.Get.RecordsPath.Should().Be("data.records");
        loaded.SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
    }

    [Fact]
    public void TheUpgrade_IsIdempotent()
    {
        var first = GatePassConfiguration.FromJson(Json(OldDocument()), out var firstNotes);
        var second = GatePassConfiguration.FromJson(first.ToJson(), out var secondNotes);

        firstNotes.Should().NotBeEmpty();
        secondNotes.Should().BeEmpty("the upgraded document carries its schema version");
        second.ToJson().Should().Be(first.ToJson());
    }

    [Fact]
    public void ADocumentWithoutAVersion_CountsAsTheFirstSchema()
    {
        var node = OldDocument();
        node.ContainsKey(nameof(GatePassConfiguration.SchemaVersion)).Should().BeFalse();

        GatePassConfiguration.FromJson(Json(node), out var notes).SchemaVersion
            .Should().Be(GatePassConfiguration.CurrentSchemaVersion);
        notes.Should().NotBeEmpty();
    }

    [Fact]
    public void AnEmptyOrMissingDocument_IsTheCurrentDefault_WithNothingToUpgrade()
    {
        GatePassConfiguration.FromJson(null, out var none).SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
        GatePassConfiguration.FromJson("{}", out var empty).SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
        none.Should().BeEmpty();
        empty.Should().BeEmpty();
    }

    [Fact]
    public void ABrokenDocument_StillThrows_SoItIsNeverSilentlyReplacedByDefaults()
    {
        var act = () => GatePassConfiguration.FromJson("{ not json");

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void AnOldDocumentThatAlreadyHadEverythingSet_JustGetsTheVersionMark()
    {
        var node = OldDocument(c =>
        {
            c.Get.RecordsPath = "data.weighbridge_records";
            c.Get.RecordItemNumberPath = "weighbridge_no";
            c.Get.RecordItemStatePath = "state";
            c.Get.SelectableRecordStates = new List<string> { "draft" };
            c.Collection.GrossRecordField = "weight_record_no";
            c.Dispatch.GrossRecordField = "weighbridge_no";
            c.Responses.InvalidStateCodes = new GatePassResponseConventions().InvalidStateCodes;
            c.LookupGatePassParameter = "gate_pass_no";
        });

        var configuration = GatePassConfiguration.FromJson(Json(node), out var notes);

        notes.Should().ContainSingle().Which.Should().Contain("marked as version");
        configuration.SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
    }

    [Fact]
    public void TheApiKey_IsNotPartOfTheConfigurationDocument()
    {
        GatePassConfiguration.Default().ToJson().ToLowerInvariant().Should().NotContain("apikey").And.NotContain("api_key");
    }
}
