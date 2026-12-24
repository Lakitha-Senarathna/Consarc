using System.Text.Json;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>What a queued Gate Pass job will send. Stored with the job so a retry never reads or changes the transaction.</summary>
public sealed class GatePassJobSnapshot
{
    public string DocumentKind { get; set; } = GatePassDocumentKind.Collection;
    public string GatePassNumber { get; set; } = string.Empty;
    public string TransactionNumber { get; set; } = string.Empty;
    public string VehicleNumber { get; set; } = string.Empty;

    /// <summary>"gross" or "tare".</summary>
    public string WeightKind { get; set; } = "gross";

    public decimal WeightKg { get; set; }
    public DateTime WeighedAtLocal { get; set; }

    /// <summary>The ERP record chosen at lookup (gross) — informational; the tare uses the record the gross returned.</summary>
    public string? LookupErpRecordNumber { get; set; }
}

/// <summary>The mapping configuration a job was built with (never contains the API key).</summary>
public sealed class GatePassJobConfig
{
    public int Version { get; set; }
    public GatePassConfiguration Configuration { get; set; } = GatePassConfiguration.Default();

    public string ToJson() => JsonSerializer.Serialize(this, GatePassConfiguration.JsonOptions);

    public static GatePassJobConfig FromJson(string json) =>
        JsonSerializer.Deserialize<GatePassJobConfig>(json, GatePassConfiguration.JsonOptions)
        ?? throw new JsonException("Job configuration snapshot is empty.");
}

public static class GatePassJobPayloads
{
    /// <summary>Placeholder body of a tare job whose gross has not delivered yet. Never sent.</summary>
    public const string WaitingForGross = "{\"truckmate\":\"waiting_for_gross_record\"}";

    public static bool IsWaitingForGross(string? payload) =>
        string.Equals(payload?.Trim(), WaitingForGross, StringComparison.Ordinal);

    public static JsonSerializerOptions Json => GatePassConfiguration.JsonOptions;

    public static GatePassJobSnapshot ReadSnapshot(ErpSyncOutbox job) =>
        JsonSerializer.Deserialize<GatePassJobSnapshot>(job.CanonicalTransactionSnapshotJson, Json)
        ?? throw new JsonException("Job snapshot is empty.");

    public static bool IsGatePassOperation(ErpSyncOperationType type) =>
        type is ErpSyncOperationType.GatePassGross or ErpSyncOperationType.GatePassTare;

    /// <summary>Builds the tare body from the job's own snapshot and configuration plus the record the gross returned.</summary>
    public static string BuildTarePayload(ErpSyncOutbox tareJob, string erpRecordNumber, GatePassConfiguration? configurationOverride = null)
    {
        var snapshot = ReadSnapshot(tareJob);
        var configuration = configurationOverride ?? GatePassJobConfig.FromJson(tareJob.ProfileSnapshotJson).Configuration;
        return GatePassMappingEngine.BuildTarePayload(
            configuration,
            snapshot.DocumentKind,
            erpRecordNumber,
            snapshot.WeightKg,
            snapshot.GatePassNumber,
            snapshot.WeighedAtLocal);
    }

    public static string BuildGrossPayload(ErpSyncOutbox grossJob, GatePassConfiguration? configurationOverride = null)
    {
        var snapshot = ReadSnapshot(grossJob);
        var configuration = configurationOverride ?? GatePassJobConfig.FromJson(grossJob.ProfileSnapshotJson).Configuration;
        return GatePassMappingEngine.BuildGrossPayload(
            configuration,
            snapshot.DocumentKind,
            snapshot.GatePassNumber,
            snapshot.WeightKg,
            snapshot.LookupErpRecordNumber,
            snapshot.WeighedAtLocal);
    }
}
