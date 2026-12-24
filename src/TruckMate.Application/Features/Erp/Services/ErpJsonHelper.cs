using System.Text.Json;
using System.Text.Json.Nodes;

namespace TruckMate.Application.Features.Erp.Services;

public static class ErpJsonHelper
{
    public static string NormalizeObjectJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "{}";

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("JSON value must be an object.");

        return JsonSerializer.Serialize(document.RootElement, JsonOptions);
    }

    public static Dictionary<string, string> ParseStringMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("JSON value must be an object.");

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                continue;

            var value = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString()
                : property.Value.ToString();

            if (!string.IsNullOrWhiteSpace(property.Name) && !string.IsNullOrWhiteSpace(value))
                result[property.Name.Trim()] = value!.Trim();
        }

        return result;
    }

    public static string MaskSecretsInJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "{}";

        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
                return "{}";

            return JsonSerializer.Serialize(MaskNode(node, parentName: null), JsonOptions);
        }
        catch
        {
            return "{}";
        }
    }

    public static object? ExtractValue(JsonElement element, string path)
    {
        if (!TryExtractElement(element, path, out var current))
            return null;

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number when current.TryGetDecimal(out var number) => number,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            JsonValueKind.Undefined => null,
            _ => current.GetRawText()
        };
    }

    public static bool TryExtractElement(JsonElement element, string path, out JsonElement value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var current = element;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind != JsonValueKind.Object ||
                !current.TryGetProperty(segment, out current))
            {
                return false;
            }
        }

        value = current;
        return true;
    }

    /// <summary>Placeholder that replaces secret values in displays. It must never be sent to an ERP.</summary>
    public const string MaskedValue = "***";

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true
    };

    private static bool IsSecretName(string name)
    {
        return name.Contains("key", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("token", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("authorization", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("password", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("encrypted", StringComparison.OrdinalIgnoreCase);
    }

    private static JsonNode MaskNode(JsonNode node, string? parentName)
    {
        if (!string.IsNullOrWhiteSpace(parentName) && IsSecretName(parentName))
            return JsonValue.Create(MaskedValue)!;

        if (node is JsonObject obj)
        {
            var masked = new JsonObject();
            foreach (var property in obj)
                masked[property.Key] = property.Value is null
                    ? null
                    : MaskNode(property.Value, property.Key);

            return masked;
        }

        if (node is JsonArray array)
        {
            var masked = new JsonArray();
            foreach (var item in array)
                masked.Add(item is null ? null : MaskNode(item, parentName));

            return masked;
        }

        return node.DeepClone();
    }
}
