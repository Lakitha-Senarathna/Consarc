using System.Text.Json;
using TruckMate.Application.Common;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpInboundPreviewParser
{
    /// <summary>
    /// Parses every row of the response. When the response contains more than <paramref name="maxRows"/> rows
    /// the parse fails with a clear message; rows are never silently dropped.
    /// </summary>
    public Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>> ParseRows(
        string responseJson,
        string mappingJson,
        int maxRows)
    {
        return Parse(responseJson, mappingJson, maxRows, truncateToMaxRows: false);
    }

    /// <summary>
    /// Parses at most <paramref name="maxRows"/> rows for an on-screen sample. Truncation is intentional here
    /// and must not be used for data that is synchronized.
    /// </summary>
    public Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>> ParseSampleRows(
        string responseJson,
        string mappingJson,
        int maxRows)
    {
        return Parse(responseJson, mappingJson, maxRows, truncateToMaxRows: true);
    }

    private static Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>> Parse(
        string responseJson,
        string mappingJson,
        int maxRows,
        bool truncateToMaxRows)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
            return Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>>.Failure("Response body is empty.");

        if (maxRows <= 0)
            maxRows = 10;

        var mapping = ErpJsonHelper.ParseStringMap(mappingJson);
        if (mapping.Count == 0)
            return Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>>.Failure("Response mapping JSON is required for preview parsing.");

        using var document = JsonDocument.Parse(responseJson);
        var sourceRows = FindRows(document.RootElement).ToList();
        if (!truncateToMaxRows && sourceRows.Count > maxRows)
        {
            return Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>>.Failure(
                $"The ERP response contains {sourceRows.Count} records, which exceeds the maximum allowed record count of {maxRows}. " +
                "Nothing was loaded. Narrow the ERP endpoint filter or query parameters and try again.");
        }

        var rows = sourceRows
            .Take(maxRows)
            .Select(row => BuildPreviewRow(row, mapping))
            .ToList();

        return Result<IReadOnlyList<IReadOnlyDictionary<string, string?>>>.Success(rows);
    }

    private static IEnumerable<JsonElement> FindRows(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
            return root.EnumerateArray();

        if (root.ValueKind != JsonValueKind.Object)
            return Array.Empty<JsonElement>();

        foreach (var propertyName in new[] { "data", "result", "records", "items" })
        {
            if (root.TryGetProperty(propertyName, out var array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                return array.EnumerateArray();
            }
        }

        return new[] { root };
    }

    private static IReadOnlyDictionary<string, string?> BuildPreviewRow(JsonElement row, Dictionary<string, string> mapping)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        foreach (var (localField, remotePath) in mapping)
        {
            if (!ErpJsonHelper.TryExtractElement(row, remotePath, out var value))
            {
                result[localField] = null;
                continue;
            }

            result[localField] = ConvertMappedValue(localField, value, errors);
        }

        if (errors.Count > 0)
            result["__mapping_error"] = string.Join(" ", errors.Distinct(StringComparer.Ordinal));

        return result;
    }

    private static string? ConvertMappedValue(string localField, JsonElement value, List<string> errors)
    {
        if (string.Equals(localField, "is_active", StringComparison.OrdinalIgnoreCase))
        {
            return value.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => AddUnsupportedError(localField, errors)
            };
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => AddUnsupportedError(localField, errors)
        };
    }

    private static string? AddUnsupportedError(string localField, List<string> errors)
    {
        errors.Add($"Mapped field '{localField}' contains an unsupported JSON value type.");
        return null;
    }
}
