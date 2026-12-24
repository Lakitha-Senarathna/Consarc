using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TruckMate.Application.Anpr;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

public sealed class GatePassPreviewField
{
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string? Value { get; init; }
    public bool Required { get; init; }

    /// <summary>"Found", "Missing" or "Not mapped".</summary>
    public string Status { get; init; } = string.Empty;
}

public sealed class GatePassMappingPreview
{
    public IReadOnlyList<GatePassPreviewField> Fields { get; init; } = Array.Empty<GatePassPreviewField>();
    public IReadOnlyList<GatePassCandidate> Candidates { get; init; } = Array.Empty<GatePassCandidate>();
    public IReadOnlyList<string> Problems { get; init; } = Array.Empty<string>();
    public string? GrossPayload { get; init; }
    public string? TarePayload { get; init; }
}

/// <summary>
/// Turns ERP responses into typed fields and TruckMate weights into request bodies, using only the configured field names.
/// Pure and side-effect free.
/// </summary>
public static class GatePassMappingEngine
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------------------------------------------------------------- GET: response -> candidates

    public static IReadOnlyList<GatePassCandidate> ReadCandidates(
        JsonElement root,
        GatePassConfiguration configuration,
        string requestedVehicleNumber)
    {
        var get = configuration.Get;

        // The Weighbridge API lookup describes ONE gate pass at the root (data.*); its dispatch records are only listed.
        if (GatePassJsonPath.GetText(root, get.GatePassNumber) is not null)
        {
            var pass = BuildCandidate(root, false, configuration, requestedVehicleNumber);
            if (!IsSelectRecord(pass.NextWeight) ||
                !GatePassJsonPath.TryGet(root, get.RecordsPath, out var listed) || listed.ValueKind != JsonValueKind.Array)
            {
                return new[] { pass };
            }

            // several open dispatch records: each is one choice. Only a record that can take a first weight is selectable.
            var choices = new List<GatePassCandidate>();
            foreach (var record in listed.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object))
            {
                var number = GatePassJsonPath.GetText(record, get.RecordItemNumberPath);
                if (number is null)
                    continue;

                var recordState = GatePassJsonPath.GetText(record, get.RecordItemStatePath);
                var selectable = get.SelectableRecordStates.Count == 0 ||
                    (recordState is not null && get.SelectableRecordStates.Any(x => string.Equals(x, recordState, StringComparison.OrdinalIgnoreCase)));
                choices.Add(pass.ForRecord(
                    number,
                    recordState,
                    selectable ? null : $"Record {number} is in state '{recordState ?? "unknown"}' and cannot take a first weight."));
            }

            return choices.Count > 0
                ? choices
                : new[] { pass.WithBlockingReason($"The ERP asks to select a record for Gate Pass {pass.GatePassNumber} but lists none.") };
        }

        var items = new List<(JsonElement Element, bool Relative)>();

        if (GatePassJsonPath.TryGet(root, get.RecordsPath, out var records) && records.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(records.EnumerateArray().Select(x => (x, true)));
        }
        else if (GatePassJsonPath.TryGet(root, get.RootPath, out var data) && data.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(data.EnumerateArray().Select(x => (x, true)));
        }
        else
        {
            items.Add((root, false));
        }

        return items
            .Where(x => x.Element.ValueKind == JsonValueKind.Object)
            .Select(x => BuildCandidate(x.Element, x.Relative, configuration, requestedVehicleNumber))
            .ToList();
    }

    private static GatePassCandidate BuildCandidate(
        JsonElement item,
        bool relative,
        GatePassConfiguration configuration,
        string requestedVehicleNumber)
    {
        var get = configuration.Get;

        string? Text(string path) => GatePassJsonPath.GetText(item, Localize(path, relative, get));
        bool? Flag(string path) => GatePassJsonPath.GetBool(item, Localize(path, relative, get));

        var vehicle = Text(get.VehicleNumber);
        var gatePass = Text(get.GatePassNumber);
        var flow = Text(get.ErpFlow);
        var operation = Text(get.OperationCode);
        var next = Text(get.NextWeight);
        var state = string.IsNullOrWhiteSpace(get.State) ? null : Text(get.State);
        var ready = string.IsNullOrWhiteSpace(get.ReadyToWeigh) ? null : Flag(get.ReadyToWeigh);
        var warnings = string.IsNullOrWhiteSpace(get.Warnings)
            ? Array.Empty<string>()
            : GatePassJsonPath.GetTexts(item, Localize(get.Warnings, relative, get)).ToArray();

        var rule = ResolveRule(configuration, flow, operation);
        var blocking = FindBlockingReason(
            configuration, requestedVehicleNumber, vehicle, gatePass, flow, operation, rule, state, ready, next, warnings);

        return new GatePassCandidate
        {
            VehicleNumber = vehicle ?? string.Empty,
            GatePassNumber = gatePass ?? string.Empty,
            DriverName = Text(get.DriverName),
            SupplierName = Text(get.SupplierName),
            Material = Text(get.Material),
            ErpFlow = flow,
            OperationCode = operation,
            TransferNumber = string.IsNullOrWhiteSpace(get.TransferNumber) ? null : Text(get.TransferNumber),
            ErpRecordNumber = string.IsNullOrWhiteSpace(get.ErpRecordNumber) ? null : Text(get.ErpRecordNumber),
            ReadyToWeigh = ready,
            NextWeight = next,
            State = state,
            Warnings = warnings,
            DocumentKind = rule?.Document,
            Direction = rule is null ? null : ToDirection(rule.Direction),
            BlockingReason = blocking
        };
    }

    private static string? FindBlockingReason(
        GatePassConfiguration configuration,
        string requestedVehicle,
        string? vehicle,
        string? gatePass,
        string? flow,
        string? operation,
        GatePassFlowRule? rule,
        string? state,
        bool? ready,
        string? nextWeight,
        IReadOnlyList<string> warnings)
    {
        if (gatePass is null)
            return "The ERP did not return a Gate Pass number, so nothing can be verified. Ask a Super Admin to check the GET mapping.";

        if (vehicle is null)
            return "The ERP response does not state the vehicle number, so the Gate Pass cannot be verified for this vehicle.";

        if (CanonicalVehicle(vehicle) != CanonicalVehicle(requestedVehicle))
            return $"Gate Pass {gatePass} belongs to vehicle {vehicle}, not {requestedVehicle}.";

        if (rule is null)
        {
            return string.IsNullOrWhiteSpace(flow)
                ? "The ERP did not state the flow of this Gate Pass, so IN/OUT and the weighing endpoints cannot be chosen."
                : $"No IN/OUT mapping is configured for ERP flow '{flow}'" +
                  (string.IsNullOrWhiteSpace(operation) ? "." : $" / operation '{operation}'.") +
                  " A Super Admin must add the mapping; the direction is never guessed.";
        }

        var allowed = configuration.Get.AllowedStates;
        if (allowed.Count > 0 && (state is null || !allowed.Any(x => string.Equals(x, state, StringComparison.OrdinalIgnoreCase))))
            return $"Gate Pass {gatePass} is in state '{state ?? "unknown"}', which is not allowed for weighing.";

        var isDispatch = string.Equals(rule.Document, GatePassDocumentKind.Dispatch, StringComparison.Ordinal);
        var readyMapped = !string.IsNullOrWhiteSpace(configuration.Get.ReadyToWeigh);
        if (isDispatch && readyMapped && ready is null)
            return $"The ERP did not state whether Gate Pass {gatePass} is ready to weigh.";

        if (ready == false)
        {
            var detail = warnings.Count > 0 ? " " + string.Join(" ", warnings) : string.Empty;
            return $"Gate Pass {gatePass} is not ready to weigh.{detail}";
        }

        // next_weight exists for Dispatch only (the Collection lookup does not return it, so no such rule applies there).
        if (isDispatch)
        {
            var next = nextWeight?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(next))
                return $"The ERP reports nothing left to weigh for Gate Pass {gatePass} (it may already be weighed).";

            if (next is not ("gross" or SelectRecord))
            {
                return $"The ERP expects the next weight of Gate Pass {gatePass} to be '{nextWeight}', but a new weighing always starts with the gross weight. Resolve this in the ERP first.";
            }
        }

        return null;
    }

    /// <summary>The Weighbridge API value of next_weight when several open dispatch records exist.</summary>
    public const string SelectRecord = "select_record";

    public static bool IsSelectRecord(string? nextWeight) =>
        string.Equals(nextWeight?.Trim(), SelectRecord, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The ERP may write the same plate with other spaces, dashes or case ("WP CA-1234" / "WPCA1234"). Only letters and digits
    /// decide whether a Gate Pass belongs to the vehicle on the scale.
    /// </summary>
    internal static string CanonicalVehicle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
    }

    private static string Localize(string path, bool relative, GatePassGetMapping get)
    {
        if (!relative || string.IsNullOrWhiteSpace(get.RootPath))
            return path;

        var prefix = get.RootPath + ".";
        return path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..] : path;
    }

    public static GatePassFlowRule? ResolveRule(GatePassConfiguration configuration, string? flow, string? operationCode)
    {
        if (string.IsNullOrWhiteSpace(flow))
            return null;

        var flowKey = flow.Trim();
        var operationKey = operationCode?.Trim() ?? string.Empty;

        var rules = configuration.FlowRules
            .Where(x => string.Equals(x.Flow?.Trim(), flowKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return rules.FirstOrDefault(x =>
                   !string.IsNullOrWhiteSpace(x.OperationCode) &&
                   string.Equals(x.OperationCode.Trim(), operationKey, StringComparison.OrdinalIgnoreCase))
               ?? rules.FirstOrDefault(x => string.IsNullOrWhiteSpace(x.OperationCode));
    }

    public static DirectionType? ToDirection(string? direction) => direction?.Trim().ToUpperInvariant() switch
    {
        "IN" => DirectionType.GR,
        "OUT" => DirectionType.GD,
        "IT" => DirectionType.IT,
        _ => null
    };

    // ---------------------------------------------------------------- responses: errors and record numbers

    public static (string? Code, string? Message) ReadError(JsonElement root, GatePassConfiguration configuration)
    {
        string? code = null;
        string? message = null;

        foreach (var path in configuration.Responses.ErrorCodePaths)
        {
            code = GatePassJsonPath.GetText(root, path);
            if (code is not null)
                break;
        }

        foreach (var path in configuration.Responses.ErrorMessagePaths)
        {
            message = GatePassJsonPath.GetText(root, path);
            if (message is not null)
                break;
        }

        return (code, message);
    }

    /// <summary>True when the body says success is false, whatever the HTTP status.</summary>
    public static bool BodyReportsFailure(JsonElement root, GatePassConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration.Responses.SuccessPath) &&
        GatePassJsonPath.GetBool(root, configuration.Responses.SuccessPath) == false;

    public static string? ReadRecordNumber(JsonElement root, string? path) => GatePassJsonPath.GetText(root, path);

    // ---------------------------------------------------------------- POST: weights -> request bodies

    public static string BuildGrossPayload(
        GatePassConfiguration configuration,
        string documentKind,
        string gatePassNumber,
        decimal grossWeightKg,
        string? erpRecordNumber,
        DateTime? weighedAtLocal)
    {
        var map = configuration.PostMappingFor(documentKind);
        return Write(writer =>
        {
            writer.WriteString(map.GrossGatePassField, gatePassNumber);
            WriteWeight(writer, map.GrossWeightField, grossWeightKg);
            if (!string.IsNullOrWhiteSpace(map.GrossRecordField) && !string.IsNullOrWhiteSpace(erpRecordNumber))
                writer.WriteString(map.GrossRecordField, erpRecordNumber);
            if (!string.IsNullOrWhiteSpace(map.GrossTimestampField) && weighedAtLocal.HasValue)
                writer.WriteString(map.GrossTimestampField, FormatTimestamp(weighedAtLocal.Value));
        });
    }

    public static string BuildTarePayload(
        GatePassConfiguration configuration,
        string documentKind,
        string erpRecordNumber,
        decimal tareWeightKg,
        string? gatePassNumber,
        DateTime? weighedAtLocal)
    {
        var map = configuration.PostMappingFor(documentKind);
        return Write(writer =>
        {
            writer.WriteString(map.TareRecordField, erpRecordNumber);
            WriteWeight(writer, map.TareWeightField, tareWeightKg);
            if (!string.IsNullOrWhiteSpace(map.TareGatePassField) && !string.IsNullOrWhiteSpace(gatePassNumber))
                writer.WriteString(map.TareGatePassField, gatePassNumber);
            if (!string.IsNullOrWhiteSpace(map.TareTimestampField) && weighedAtLocal.HasValue)
                writer.WriteString(map.TareTimestampField, FormatTimestamp(weighedAtLocal.Value));
        });
    }

    /// <summary>ISO 8601 with the local UTC offset, e.g. 2026-11-18T09:30:00+05:30.</summary>
    public static string FormatTimestamp(DateTime local)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Local);
        return new DateTimeOffset(unspecified).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    private static void WriteWeight(Utf8JsonWriter writer, string name, decimal kilograms)
    {
        // Decimal kilograms, at most two decimals, no trailing zeros (9000.5, 4000).
        var text = decimal.Round(kilograms, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture);
        writer.WriteNumber(name, decimal.Parse(text, CultureInfo.InvariantCulture));
    }

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // ---------------------------------------------------------------- Test mapping preview

    public static GatePassMappingPreview Preview(
        GatePassConfiguration configuration,
        string? sampleJson,
        string? vehicleNumber,
        decimal sampleGrossKg = 9000.5m,
        decimal sampleTareKg = 4000m)
    {
        var problems = new List<string>();
        var errors = GatePassConfigurationValidator.Validate(configuration);
        problems.AddRange(errors.Select(x => "Configuration: " + x));

        if (string.IsNullOrWhiteSpace(sampleJson))
        {
            problems.Add("Paste or load a sample GET response first.");
            return new GatePassMappingPreview { Problems = problems };
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(sampleJson);
        }
        catch (JsonException ex)
        {
            problems.Add("The sample is not valid JSON: " + ex.Message);
            return new GatePassMappingPreview { Problems = problems };
        }

        using (document)
        {
            var root = document.RootElement.Clone();
            var get = configuration.Get;
            var fields = new List<GatePassPreviewField>();

            void Field(string name, string path, bool required)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    fields.Add(new GatePassPreviewField { Name = name, Path = string.Empty, Required = required, Status = "Not mapped" });
                    if (required)
                        problems.Add($"{name} is required but has no JSON path.");
                    return;
                }

                var value = ReadPreviewValue(root, configuration, path);
                var found = value is not null;
                fields.Add(new GatePassPreviewField
                {
                    Name = name,
                    Path = path,
                    Value = value,
                    Required = required,
                    Status = found ? "Found" : "Missing"
                });

                if (!found && required)
                    problems.Add($"Required path '{path}' ({name}) was not found in the sample.");
            }

            Field("Vehicle Number", get.VehicleNumber, true);
            Field("Gate Pass Number", get.GatePassNumber, true);
            Field("ERP Flow", get.ErpFlow, true);
            Field("Operation Code", get.OperationCode, false);
            Field("Driver Name", get.DriverName, false);
            Field("Supplier / Customer", get.SupplierName, false);
            Field("Material", get.Material, false);
            Field("Transfer Number", get.TransferNumber, false);
            Field("ERP Record Number", get.ErpRecordNumber, false);
            Field("Ready To Weigh", get.ReadyToWeigh, false);
            Field("Next Weight", get.NextWeight, false);
            Field("Warnings", get.Warnings, false);
            Field("State", get.State, false);

            var expectedVehicle = string.IsNullOrWhiteSpace(vehicleNumber)
                ? GatePassJsonPath.GetText(root, get.VehicleNumber) ?? string.Empty
                : vehicleNumber.Trim();

            var candidates = ReadCandidates(root, configuration, expectedVehicle);
            if (candidates.Count == 0)
                problems.Add("No Gate Pass record could be read from the sample.");

            foreach (var candidate in candidates.Where(x => !x.IsUsable))
                problems.Add($"Gate Pass '{candidate.GatePassNumber}': {candidate.BlockingReason}");

            string? gross = null;
            string? tare = null;
            var first = candidates.FirstOrDefault(x => x.DocumentKind is not null) ?? candidates.FirstOrDefault();
            if (first is not null && first.DocumentKind is not null && errors.Count == 0)
            {
                gross = BuildGrossPayload(
                    configuration, first.DocumentKind,
                    string.IsNullOrWhiteSpace(first.GatePassNumber) ? "GP/SAMPLE/00001" : first.GatePassNumber,
                    sampleGrossKg, first.ErpRecordNumber, DateTime.Now);
                tare = BuildTarePayload(
                    configuration, first.DocumentKind, "REC/SAMPLE/00001", sampleTareKg,
                    first.GatePassNumber, DateTime.Now);
            }

            return new GatePassMappingPreview
            {
                Fields = fields,
                Candidates = candidates,
                Problems = problems,
                GrossPayload = gross,
                TarePayload = tare
            };
        }
    }

    private static string? ReadPreviewValue(JsonElement root, GatePassConfiguration configuration, string path)
    {
        // Show list fields as their joined texts, scalar fields as text; for record lists read the first record.
        var direct = GatePassJsonPath.GetText(root, path);
        if (direct is not null)
            return direct;

        // A JSON false is shown as such (it is "no value" for text fields, a real answer for ready_to_weigh).
        if (GatePassJsonPath.TryGet(root, path, out var raw) && raw.ValueKind == JsonValueKind.False)
            return "false";

        var texts = GatePassJsonPath.GetTexts(root, path);
        if (texts.Count > 0)
            return string.Join("; ", texts);

        var get = configuration.Get;
        if (GatePassJsonPath.TryGet(root, get.RecordsPath, out var records) &&
            records.ValueKind == JsonValueKind.Array && records.GetArrayLength() > 0)
        {
            var prefix = string.IsNullOrWhiteSpace(get.RootPath) ? null : get.RootPath + ".";
            var local = prefix is not null && path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..] : path;
            return GatePassJsonPath.GetText(records[0], local)
                   ?? string.Join("; ", GatePassJsonPath.GetTexts(records[0], local)).NullIfEmpty();
        }

        return null;
    }

    private static string? NullIfEmpty(this string value) => value.Length == 0 ? null : value;
}
