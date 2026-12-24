using System.Text.Json;
using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpPreviewTests
{
    [Fact]
    public void InboundPreviewParser_MapsRowsUsingConfiguredPaths()
    {
        var parser = new ErpInboundPreviewParser();
        const string json = """
                            {
                              "data": [
                                { "id": 10, "code": "SUP001", "name": "Demo Supplier" }
                              ]
                            }
                            """;
        const string mapping = """
                               {
                                 "external_id": "id",
                                 "code": "code",
                                 "name": "name"
                               }
                               """;

        var result = parser.ParseRows(json, mapping, 10);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle();
        result.Value!.Single()["code"].Should().Be("SUP001");
        result.Value!.Single()["name"].Should().Be("Demo Supplier");
        result.Value!.Single()["external_id"].Should().Be("10");
    }

    [Fact]
    public void InboundPreviewParser_WhenOdooStyleCharValueIsFalse_MapsItAsMissing()
    {
        var parser = new ErpInboundPreviewParser();
        const string json = """[{"id":10606,"code":false,"name":"Supplier"}]""";
        const string mapping = """{"external_id":"id","code":"code","name":"name"}""";

        var result = parser.ParseRows(json, mapping, 10);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value.Should().ContainSingle();
        result.Value!.Single()["code"].Should().BeNull();
        result.Value.Single()["code"].Should().NotBe("False");
    }

    [Fact]
    public void InboundPreviewParser_WhenRowsExceedMaximum_FailsInsteadOfSilentlyTruncating()
    {
        var parser = new ErpInboundPreviewParser();
        const string json = """[{"id":1,"name":"A"},{"id":2,"name":"B"},{"id":3,"name":"C"}]""";
        const string mapping = """{"external_id":"id","name":"name"}""";

        var result = parser.ParseRows(json, mapping, 2);

        result.IsSuccess.Should().BeFalse();
        result.Value.Should().BeNull();
        result.Error.Should().Contain("maximum allowed record count of 2");
        result.Error.Should().Contain("3 records");
    }

    [Fact]
    public void InboundPreviewParser_WhenRowsEqualMaximum_ReturnsEveryRow()
    {
        var parser = new ErpInboundPreviewParser();
        const string json = """[{"id":1,"name":"A"},{"id":2,"name":"B"}]""";
        const string mapping = """{"external_id":"id","name":"name"}""";

        var result = parser.ParseRows(json, mapping, 2);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value.Should().HaveCount(2);
    }

    [Fact]
    public void InboundPreviewParser_ParseSampleRows_TruncatesToRequestedSampleSize()
    {
        var parser = new ErpInboundPreviewParser();
        const string json = """[{"id":1,"name":"A"},{"id":2,"name":"B"},{"id":3,"name":"C"}]""";
        const string mapping = """{"external_id":"id","name":"name"}""";

        var result = parser.ParseSampleRows(json, mapping, 2);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value.Should().HaveCount(2);
    }

    [Fact]
    public async Task PayloadBuilder_WhenNoTransactionId_BuildsSampleOdooPayload()
    {
        var builder = CreatePayloadBuilder();
        var profile = ErpIntegrationProfile.Create("Default");
        profile.ConfigureTransactionEndpoint(
            true,
            "https://example.test/transactions",
            "POST",
            "{}",
            """
            {
              "supplier_code": "SupplierCode",
              "material_code": "MaterialCode",
              "po_number": "PurchaseOrderNumber",
              "net_weight": "FinalNetWeightKilograms"
            }
            """);

        var result = await builder.BuildAsync(profile, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.JsonPayload.Should().Contain("\"supplier_code\": \"SUP002\"");
        result.Value!.JsonPayload.Should().Contain("\"material_code\": \"MAT001\"");
        result.Value!.JsonPayload.Should().Contain("\"po_number\": \"PO00012\"");
    }

    [Fact]
    public async Task PayloadBuilder_WhenSampleMapsFinalNetWeightKilograms_IncludesNetWeight()
    {
        var builder = CreatePayloadBuilder();
        var profile = ErpIntegrationProfile.Create("Default");
        profile.ConfigureTransactionEndpoint(
            true,
            "https://example.test/transactions",
            "POST",
            "{}",
            """{"net_weight":"FinalNetWeightKilograms"}""");

        var result = await builder.BuildAsync(profile, null);

        result.IsSuccess.Should().BeTrue(result.Error);
        using var payload = JsonDocument.Parse(result.Value!.JsonPayload);
        payload.RootElement.GetProperty("net_weight").GetDecimal().Should().Be(10300m);
    }

    [Fact]
    public void PayloadBuilder_WhenSnapshotMapsFinalNetWeightKilograms_UsesPostBagDeductionWeight()
    {
        var builder = CreatePayloadBuilder();
        var profile = ErpIntegrationProfile.Create("Default");
        profile.ConfigureTransactionEndpoint(
            true,
            "https://example.test/transactions",
            "POST",
            "{}",
            """{"scale_net_weight":"NetWeight","net_weight":"FinalNetWeightKilograms"}""");
        var snapshot = new ErpCompletedTransactionSnapshotDto
        {
            NetWeight = 100m,
            ScaleNetWeightKilograms = 100m,
            BagDeductionKilograms = 10m,
            FinalNetWeightKilograms = 90m
        };

        var result = builder.BuildFromSnapshot(profile, snapshot);

        result.IsSuccess.Should().BeTrue(result.Error);
        using var payload = JsonDocument.Parse(result.Value!.JsonPayload);
        payload.RootElement.GetProperty("scale_net_weight").GetDecimal().Should().Be(100m);
        payload.RootElement.GetProperty("net_weight").GetDecimal().Should().Be(90m);
    }

    [Fact]
    public void OutboundFieldCatalog_ContainsNetWeightAndFinalNetWeightKilograms()
    {
        var fields = new ErpOutboundFieldCatalog().GetFields();

        fields.Should().Contain(x => x.FieldName == "NetWeight");
        fields.Should().Contain(x => x.FieldName == "FinalNetWeightKilograms");
    }

    [Fact]
    public async Task PayloadBuilder_WhenTransactionIsPending_ReturnsFailure()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-000001",
            "WP CA-1234",
            DirectionType.GR,
            1,
            2,
            null,
            null,
            null,
            14500m,
            false,
            1,
            null,
            TicketPrintMode.None);

        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(transaction);

        var builder = CreatePayloadBuilder(transactionRepository.Object);
        var profile = ErpIntegrationProfile.Create("Default");

        var result = await builder.BuildAsync(profile, 5);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Only completed transactions can be used for ERP POST preview or testing.");
    }

    private static ErpTransactionPayloadBuilder CreatePayloadBuilder(IWeighTransactionRepository? transactionRepository = null)
    {
        transactionRepository ??= Mock.Of<IWeighTransactionRepository>();
        var supplierRepository = Mock.Of<ISupplierRepository>();
        var materialRepository = Mock.Of<IMaterialRepository>();

        var timeZoneConverter = new Mock<ISriLankaTimeZoneConverter>();
        timeZoneConverter
            .Setup(x => x.ToSriLankaTime(It.IsAny<DateTime>()))
            .Returns<DateTime>(x => x);

        return new ErpTransactionPayloadBuilder(
            transactionRepository,
            supplierRepository,
            materialRepository,
            timeZoneConverter.Object);
    }
}
