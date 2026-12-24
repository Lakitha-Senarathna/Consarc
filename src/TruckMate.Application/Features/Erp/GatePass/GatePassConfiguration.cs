using System.Text.Json;
using System.Text.Json.Serialization;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>Which ERP endpoint family a Gate Pass belongs to.</summary>
public static class GatePassDocumentKind
{
    public const string Collection = "Collection";
    public const string Dispatch = "Dispatch";

    public static bool IsValid(string? value) =>
        value is Collection or Dispatch;
}

/// <summary>One configurable ERP endpoint: a path below the Base URL and its HTTP method.</summary>
public sealed class GatePassEndpoint
{
    public string Path { get; set; } = string.Empty;
    public string Method { get; set; } = "GET";

    public GatePassEndpoint() { }

    public GatePassEndpoint(string path, string method)
    {
        Path = path;
        Method = method;
    }
}

public sealed class GatePassEndpointSet
{
    public GatePassEndpoint Ping { get; set; } = new("/ping", "GET");
    public GatePassEndpoint Lookup { get; set; } = new("/lookup", "GET");
    public GatePassEndpoint CollectionGross { get; set; } = new("/weight/gross", "POST");
    public GatePassEndpoint CollectionTare { get; set; } = new("/weight/tare", "POST");
    public GatePassEndpoint DispatchGross { get; set; } = new("/dispatch/weight/gross", "POST");
    public GatePassEndpoint DispatchTare { get; set; } = new("/dispatch/weight/tare", "POST");
    public GatePassEndpoint DispatchRecords { get; set; } = new("/dispatch/records", "GET");
}

/// <summary>
/// JSON paths (dot separated, optional [index], e.g. "data.driver_name" or "data.records[0].id") that read a lookup response
/// into TruckMate's typed internal fields. An empty path means the field is not provided by the ERP. Only these named fields
/// exist: this is a field map, not a scripting engine.
/// </summary>
public sealed class GatePassGetMapping
{
    public string VehicleNumber { get; set; } = "data.vehicle_no";
    public string GatePassNumber { get; set; } = "data.gate_pass_no";
    public string DriverName { get; set; } = "data.driver_name";
    public string SupplierName { get; set; } = "data.partner_name";
    public string Material { get; set; } = "data.material_category";
    public string ErpFlow { get; set; } = "data.flow";
    public string OperationCode { get; set; } = "data.operation_code";
    public string TransferNumber { get; set; } = "data.transfer_no";
    public string ErpRecordNumber { get; set; } = "data.weighbridge_no";
    public string ReadyToWeigh { get; set; } = "data.ready_to_weigh";
    public string NextWeight { get; set; } = "data.next_weight";
    public string Warnings { get; set; } = "data.warnings";
    public string State { get; set; } = string.Empty;

    /// <summary>Prefix removed from the paths above when a list of records is read item by item.</summary>
    public string RootPath { get; set; } = "data";

    /// <summary>
    /// Where the ERP lists the weighbridge records of a dispatch trip (the lookup's weighbridge_records). When the lookup says
    /// next_weight = select_record, each listed record becomes one choice for the operator.
    /// </summary>
    public string RecordsPath { get; set; } = "data.weighbridge_records";

    /// <summary>Record number inside one listed record (relative to the record).</summary>
    public string RecordItemNumberPath { get; set; } = "weighbridge_no";

    /// <summary>Record state inside one listed record (relative to the record).</summary>
    public string RecordItemStatePath { get; set; } = "state";

    /// <summary>Record states that can take a first (gross) weight. A record in any other state is shown but cannot be chosen.</summary>
    public List<string> SelectableRecordStates { get; set; } = new() { "draft" };

    /// <summary>States that make a Gate Pass usable. Empty means every state is accepted.</summary>
    public List<string> AllowedStates { get; set; } = new();
}

/// <summary>How the weights are sent. One instance for Collection, one for Dispatch.</summary>
public sealed class GatePassPostMapping
{
    // Gross (first weight): the Gate Pass reference and the gross weight.
    public string GrossGatePassField { get; set; } = "gate_pass_no";
    public string GrossWeightField { get; set; } = "gross_weight";
    /// <summary>Optional: also send the ERP record chosen at lookup (empty = not sent).</summary>
    public string GrossRecordField { get; set; } = string.Empty;
    public string GrossTimestampField { get; set; } = string.Empty;

    // Tare (second weight): the ERP record created by the gross and the tare weight.
    public string TareRecordField { get; set; } = string.Empty;
    public string TareWeightField { get; set; } = "tare_weight";
    public string TareGatePassField { get; set; } = string.Empty;
    public string TareTimestampField { get; set; } = string.Empty;

    /// <summary>Where the gross response carries the ERP record number that the tare must reference.</summary>
    public string RecordNumberResponsePath { get; set; } = string.Empty;

    public static GatePassPostMapping CollectionDefaults() => new()
    {
        // Sent only when the ERP already held a weight record for the pass at lookup time: "weight_record_no" targets exactly that
        // record (documented: existing record to (re)weigh) instead of letting a gate-pass-only POST pick or create one.
        GrossRecordField = "weight_record_no",
        TareRecordField = "weight_record_no",
        RecordNumberResponsePath = "data.weight_record_no"
    };

    public static GatePassPostMapping DispatchDefaults() => new()
    {
        // The Weighbridge API gives weighbridge_no priority over gate_pass_no, so a record the operator chose from several
        // open ones is sent with the gross (it is only sent when a record was chosen).
        GrossRecordField = "weighbridge_no",
        TareRecordField = "weighbridge_no",
        RecordNumberResponsePath = "data.weighbridge_no"
    };
}

/// <summary>ERP flow (and optional operation code) mapped to the local document kind and direction.</summary>
public sealed class GatePassFlowRule
{
    public string Flow { get; set; } = string.Empty;

    /// <summary>Empty matches any operation code; a rule with an operation code wins over one without.</summary>
    public string OperationCode { get; set; } = string.Empty;

    /// <summary>"Collection" or "Dispatch": decides which gross/tare endpoints are used.</summary>
    public string Document { get; set; } = GatePassDocumentKind.Collection;

    /// <summary>"IN", "OUT" or "IT" (internal transfer).</summary>
    public string Direction { get; set; } = "IN";

    public GatePassFlowRule() { }

    public GatePassFlowRule(string flow, string operationCode, string document, string direction)
    {
        Flow = flow;
        OperationCode = operationCode;
        Document = document;
        Direction = direction;
    }
}

public sealed class GatePassRetryPolicy
{
    /// <summary>Total attempts (first try plus retries) before an item stops and waits for a person.</summary>
    public int MaxAttempts { get; set; } = 12;
    public int BaseDelaySeconds { get; set; } = 30;
    public int MaxDelaySeconds { get; set; } = 1800;
    public int BusyBaseDelaySeconds { get; set; } = 5;
    public int BusyMaxDelaySeconds { get; set; } = 60;
    public int PollingSeconds { get; set; } = 10;

    /// <summary>
    /// Extra "ask the ERP first" check before a repeated DISPATCH gross (optional, off by default: the guide documents that a
    /// repeated dispatch gross with the same value answers idempotent:true). A repeated COLLECTION gross is ALWAYS checked
    /// first, whatever this setting says, because the guide does not make a gate-pass-only collection gross repeatable.
    /// </summary>
    public bool ReconcileAfterAmbiguousFailure { get; set; } = false;
}

/// <summary>How the ERP signals errors in a response body.</summary>
public sealed class GatePassResponseConventions
{
    public string SuccessPath { get; set; } = "success";
    public List<string> ErrorCodePaths { get; set; } = new() { "error.code", "code" };
    public List<string> ErrorMessagePaths { get; set; } = new() { "error.message", "message" };
    public List<string> BusyCodes { get; set; } = new() { "busy" };
    public List<string> MultipleRecordsCodes { get; set; } = new() { "multiple_records" };

    /// <summary>Business-state refusals that a person must resolve (never retried): the Weighbridge API 409 codes.</summary>
    public List<string> InvalidStateCodes { get; set; } = new()
    {
        "invalid_state", "wrong_flow", "gate_pass_not_arrived", "no_transfer", "mismatch", "transfer_closed", "weighbridge_not_required"
    };
}

/// <summary>The typed, versioned ERP Gate Pass configuration (everything except the secret API key).</summary>
public sealed class GatePassConfiguration
{
    /// <summary>Mapping schema of this document. Older documents are upgraded on load (see GatePassConfigurationMigrator).</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public const int CurrentSchemaVersion = 2;
    public int TimeoutSeconds { get; set; } = 20;
    public GatePassEndpointSet Endpoints { get; set; } = new();
    public string LookupVehicleParameter { get; set; } = "vehicle_no";

    /// <summary>Lookup parameter for a Gate Pass number (used to re-check one specific pass before a Collection gross is resent).</summary>
    public string LookupGatePassParameter { get; set; } = "gate_pass_no";

    /// <summary>Query parameter that selects one record when the ERP offers several (empty: the lookup is not repeated).</summary>
    public string RecordSelectionParameter { get; set; } = string.Empty;

    public string DispatchRecordsGatePassParameter { get; set; } = "gate_pass_no";
    public GatePassGetMapping Get { get; set; } = new();
    public GatePassPostMapping Collection { get; set; } = GatePassPostMapping.CollectionDefaults();
    public GatePassPostMapping Dispatch { get; set; } = GatePassPostMapping.DispatchDefaults();
    public List<GatePassFlowRule> FlowRules { get; set; } = DefaultFlowRules();
    public GatePassRetryPolicy Retry { get; set; } = new();
    public GatePassResponseConventions Responses { get; set; } = new();

    public static List<GatePassFlowRule> DefaultFlowRules() => new()
    {
        new GatePassFlowRule("collection", string.Empty, GatePassDocumentKind.Collection, "IN"),
        new GatePassFlowRule("dispatch", "outgoing", GatePassDocumentKind.Dispatch, "OUT")
    };

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static GatePassConfiguration Default() => new();

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Reads a stored document and brings an older one up to the current schema (in memory).</summary>
    public static GatePassConfiguration FromJson(string? json) => FromJson(json, out _);

    /// <summary>As <see cref="FromJson(string?)"/>, also returning what was upgraded (empty when nothing changed).</summary>
    public static GatePassConfiguration FromJson(string? json, out IReadOnlyList<string> upgradeNotes)
    {
        upgradeNotes = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
            return Default();

        var configuration = JsonSerializer.Deserialize<GatePassConfiguration>(json, JsonOptions) ?? Default();

        // A document without a version is the first schema.
        using (var document = JsonDocument.Parse(json))
        {
            var hasVersion = document.RootElement.ValueKind == JsonValueKind.Object &&
                             document.RootElement.EnumerateObject().Any(x => string.Equals(x.Name, nameof(SchemaVersion), StringComparison.OrdinalIgnoreCase));
            if (!hasVersion)
                configuration.SchemaVersion = 1;
        }

        upgradeNotes = GatePassConfigurationMigrator.Upgrade(configuration);
        return configuration;
    }

    public GatePassConfiguration Clone() => FromJson(ToJson());

    public GatePassPostMapping PostMappingFor(string documentKind) =>
        string.Equals(documentKind, GatePassDocumentKind.Dispatch, StringComparison.Ordinal) ? Dispatch : Collection;

    public GatePassEndpoint GrossEndpointFor(string documentKind) =>
        string.Equals(documentKind, GatePassDocumentKind.Dispatch, StringComparison.Ordinal)
            ? Endpoints.DispatchGross
            : Endpoints.CollectionGross;

    public GatePassEndpoint TareEndpointFor(string documentKind) =>
        string.Equals(documentKind, GatePassDocumentKind.Dispatch, StringComparison.Ordinal)
            ? Endpoints.DispatchTare
            : Endpoints.CollectionTare;
}
