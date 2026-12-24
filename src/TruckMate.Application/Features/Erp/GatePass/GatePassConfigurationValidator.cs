using System.Text.RegularExpressions;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>
/// Validates a configuration before it can be saved. There is deliberately no setting that can switch off the mandatory Gate
/// Pass, the gross-before-tare order, the same-ERP-record rule, weight validation or authorization: the validator only checks
/// that what is configured can express those rules.
/// </summary>
public static class GatePassConfigurationValidator
{
    private static readonly Regex FieldName =
        new(@"^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ParameterName =
        new(@"^[A-Za-z_][A-Za-z0-9_\-.]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] Directions = { "IN", "OUT", "IT" };

    public static IReadOnlyList<string> Validate(GatePassConfiguration? configuration)
    {
        var errors = new List<string>();
        if (configuration is null)
        {
            errors.Add("The configuration is missing.");
            return errors;
        }

        if (configuration.TimeoutSeconds is < 5 or > 120)
            errors.Add("Connection timeout must be between 5 and 120 seconds.");

        ValidateEndpoints(configuration.Endpoints, errors);
        ValidateParameter(configuration.LookupVehicleParameter, "Lookup vehicle parameter", required: true, errors);
        ValidateParameter(configuration.LookupGatePassParameter, "Lookup Gate Pass parameter", required: false, errors);
        ValidateParameter(configuration.RecordSelectionParameter, "Record selection parameter", required: false, errors);
        ValidateParameter(configuration.DispatchRecordsGatePassParameter, "Dispatch records Gate Pass parameter", required: false, errors);
        ValidateGetMapping(configuration, errors);
        ValidatePostMapping(configuration.Collection, "Collection", errors);
        ValidatePostMapping(configuration.Dispatch, "Dispatch", errors);
        ValidateFlowRules(configuration.FlowRules, errors);
        ValidateRetry(configuration.Retry, errors);
        ValidateResponses(configuration.Responses, errors);
        return errors;
    }

    public static string? ValidateBaseUrl(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            return "Base URL is required.";

        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return "Base URL must be a full http(s) address, for example https://erp.example.com/api/weighbridge/v1.";

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return "Base URL must not contain a user name or password. Use the API key field.";

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return "Base URL must not contain a query string or fragment.";

        return null;
    }

    private static void ValidateEndpoints(GatePassEndpointSet endpoints, List<string> errors)
    {
        CheckEndpoint(endpoints.Ping, "Ping", new[] { "GET" }, errors);
        CheckEndpoint(endpoints.Lookup, "Gate Pass lookup", new[] { "GET" }, errors);
        CheckEndpoint(endpoints.CollectionGross, "Collection gross", new[] { "POST", "PUT" }, errors);
        CheckEndpoint(endpoints.CollectionTare, "Collection tare", new[] { "POST", "PUT" }, errors);
        CheckEndpoint(endpoints.DispatchGross, "Dispatch gross", new[] { "POST", "PUT" }, errors);
        CheckEndpoint(endpoints.DispatchTare, "Dispatch tare", new[] { "POST", "PUT" }, errors);
        CheckEndpoint(endpoints.DispatchRecords, "Dispatch records", new[] { "GET" }, errors);
    }

    private static void CheckEndpoint(GatePassEndpoint? endpoint, string label, string[] methods, List<string> errors)
    {
        if (endpoint is null)
        {
            errors.Add($"{label}: endpoint is missing.");
            return;
        }

        var path = endpoint.Path?.Trim() ?? string.Empty;
        if (path.Length == 0 || path[0] != '/' || path.Length > 200 ||
            path.Contains("://", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal) ||
            path.Contains('?') || path.Contains('#') || path.Any(char.IsWhiteSpace))
        {
            errors.Add($"{label}: the path must start with '/' and contain no spaces, '?', '#', '..' or a web address (it is added to the Base URL).");
        }

        var method = endpoint.Method?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!methods.Contains(method))
            errors.Add($"{label}: HTTP method must be {string.Join(" or ", methods)}.");
    }

    private static void ValidateParameter(string? value, string label, bool required, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
                errors.Add($"{label} is required.");
            return;
        }

        if (!ParameterName.IsMatch(value.Trim()))
            errors.Add($"{label} may only contain letters, digits, '_', '-' and '.'.");
    }

    private static void ValidateGetMapping(GatePassConfiguration configuration, List<string> errors)
    {
        var get = configuration.Get;
        Require(get.VehicleNumber, "GET mapping: Vehicle Number", errors);
        Require(get.GatePassNumber, "GET mapping: Gate Pass Number", errors);
        Require(get.ErpFlow, "GET mapping: ERP Flow (needed to choose the endpoints and IN/OUT)", errors);

        var optional = new (string Value, string Label)[]
        {
            (get.DriverName, "Driver Name"), (get.SupplierName, "Supplier / Customer"), (get.Material, "Material"),
            (get.OperationCode, "Operation Code"), (get.TransferNumber, "Transfer Number"),
            (get.ErpRecordNumber, "ERP Record Number"), (get.ReadyToWeigh, "Ready To Weigh"),
            (get.NextWeight, "Next Weight"), (get.Warnings, "Warnings"), (get.State, "State"),
            (get.RootPath, "Root path"), (get.RecordsPath, "Records path"),
            (get.RecordItemNumberPath, "Record number (inside a listed record)"), (get.RecordItemStatePath, "Record state (inside a listed record)")
        };

        foreach (var (value, label) in optional)
        {
            if (!string.IsNullOrWhiteSpace(value) && !GatePassJsonPath.IsValid(value))
                errors.Add($"GET mapping: '{label}' is not a valid JSON path (use letters, digits, '_', '-', '.' and [0]).");
        }

        if (configuration.FlowRules.Any(x => string.Equals(x.Document, GatePassDocumentKind.Dispatch, StringComparison.Ordinal)) &&
            string.IsNullOrWhiteSpace(get.ReadyToWeigh))
        {
            errors.Add("GET mapping: Ready To Weigh is required when a Dispatch flow is configured (the ERP's ready_to_weigh check cannot be skipped).");
        }
    }

    private static void ValidatePostMapping(GatePassPostMapping mapping, string label, List<string> errors)
    {
        Require(mapping.GrossGatePassField, $"{label} POST: gross Gate Pass field", errors);
        Require(mapping.GrossWeightField, $"{label} POST: gross weight field", errors);
        Require(mapping.TareRecordField, $"{label} POST: tare ERP record field", errors);
        Require(mapping.TareWeightField, $"{label} POST: tare weight field", errors);

        if (string.IsNullOrWhiteSpace(mapping.RecordNumberResponsePath) ||
            !GatePassJsonPath.IsValid(mapping.RecordNumberResponsePath))
        {
            errors.Add($"{label} POST: the response path of the ERP record number is required (the tare must go to the same ERP record).");
        }

        CheckNames(
            new[] { mapping.GrossGatePassField, mapping.GrossWeightField, mapping.GrossRecordField, mapping.GrossTimestampField },
            $"{label} gross", errors);
        CheckNames(
            new[] { mapping.TareRecordField, mapping.TareWeightField, mapping.TareGatePassField, mapping.TareTimestampField },
            $"{label} tare", errors);
    }

    private static void CheckNames(string?[] names, string label, List<string> errors)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (!FieldName.IsMatch(name.Trim()))
            {
                errors.Add($"{label} payload: '{name}' is not a valid property name (letters, digits and '_').");
                continue;
            }

            if (!used.Add(name.Trim()))
                errors.Add($"{label} payload: '{name}' is used for more than one value.");
        }
    }

    private static void ValidateFlowRules(List<GatePassFlowRule> rules, List<string> errors)
    {
        if (rules is null || rules.Count == 0)
        {
            errors.Add("At least one ERP flow to IN/OUT rule is required.");
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Flow))
            {
                errors.Add("Every IN/OUT rule needs an ERP flow value.");
                continue;
            }

            if (!GatePassDocumentKind.IsValid(rule.Document))
                errors.Add($"Rule '{rule.Flow}': the document must be Collection or Dispatch.");

            if (!Directions.Contains(rule.Direction?.Trim().ToUpperInvariant() ?? string.Empty))
                errors.Add($"Rule '{rule.Flow}': the direction must be IN, OUT or IT (internal transfer).");

            if (!seen.Add($"{rule.Flow.Trim()}|{rule.OperationCode?.Trim()}"))
                errors.Add($"Rule '{rule.Flow}' / '{rule.OperationCode}' is listed twice.");
        }
    }

    private static void ValidateRetry(GatePassRetryPolicy retry, List<string> errors)
    {
        if (retry.MaxAttempts is < 1 or > 50)
            errors.Add("Retry: maximum attempts must be between 1 and 50.");
        if (retry.BaseDelaySeconds is < 1 or > 3600)
            errors.Add("Retry: first delay must be between 1 and 3600 seconds.");
        if (retry.MaxDelaySeconds < retry.BaseDelaySeconds || retry.MaxDelaySeconds > 86400)
            errors.Add("Retry: longest delay must be at least the first delay and at most 86400 seconds.");
        if (retry.BusyBaseDelaySeconds is < 1 or > 600)
            errors.Add("Retry: busy (409) first delay must be between 1 and 600 seconds.");
        if (retry.BusyMaxDelaySeconds < retry.BusyBaseDelaySeconds || retry.BusyMaxDelaySeconds > 3600)
            errors.Add("Retry: busy (409) longest delay must be at least its first delay and at most 3600 seconds.");
        if (retry.PollingSeconds is < 2 or > 300)
            errors.Add("Retry: background check interval must be between 2 and 300 seconds.");
    }

    private static void ValidateResponses(GatePassResponseConventions responses, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(responses.SuccessPath) && !GatePassJsonPath.IsValid(responses.SuccessPath))
            errors.Add("Response conventions: the success path is not a valid JSON path.");

        foreach (var path in responses.ErrorCodePaths.Concat(responses.ErrorMessagePaths))
        {
            if (!GatePassJsonPath.IsValid(path))
                errors.Add($"Response conventions: '{path}' is not a valid JSON path.");
        }
    }

    private static void Require(string? value, string label, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
            errors.Add($"{label} is required.");
        else if (label.StartsWith("GET mapping", StringComparison.Ordinal) && !GatePassJsonPath.IsValid(value))
            errors.Add($"{label} is not a valid JSON path.");
        else if (!label.StartsWith("GET mapping", StringComparison.Ordinal) && !FieldName.IsMatch(value.Trim()))
            errors.Add($"{label}: '{value}' is not a valid property name (letters, digits and '_').");
    }
}
