using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>
/// Minimal, safe JSON path reader: "a.b.c" and "a.list[0].x". No wildcards, filters or expressions, so a mapping can only
/// ever read a value, never run logic.
/// </summary>
public static class GatePassJsonPath
{
    private static readonly Regex SegmentPattern =
        new(@"^[A-Za-z0-9_\-]+(\[\d{1,4}\])*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValid(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 200)
            return false;

        return path.Split('.').All(segment => SegmentPattern.IsMatch(segment));
    }

    public static bool TryGet(JsonElement root, string? path, out JsonElement value)
    {
        value = default;
        if (!IsValid(path))
            return false;

        var current = root;
        foreach (var segment in path!.Split('.'))
        {
            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];

            if (name.Length > 0)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
                    return false;
            }

            if (bracket >= 0)
            {
                foreach (Match index in Regex.Matches(segment[bracket..], @"\[(\d+)\]"))
                {
                    var position = int.Parse(index.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (current.ValueKind != JsonValueKind.Array || position >= current.GetArrayLength())
                        return false;

                    current = current[position];
                }
            }
        }

        value = current;
        return true;
    }

    /// <summary>Reads a string/number/bool value as text. Null, objects and arrays yield null.</summary>
    public static string? GetText(JsonElement root, string? path)
    {
        if (!TryGet(root, path, out var element))
            return null;

        return element.ValueKind switch
        {
            JsonValueKind.String => NormalizeText(element.GetString()),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            // Odoo writes "no value" as false (for example weighbridge_no: false): that is an absent value, not the text "false".
            JsonValueKind.False => null,
            _ => null
        };
    }

    public static bool? GetBool(JsonElement root, string? path)
    {
        if (!TryGet(root, path, out var element))
            return null;

        switch (element.ValueKind)
        {
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number: return element.TryGetInt32(out var number) ? number != 0 : null;
            case JsonValueKind.String:
                var text = element.GetString()?.Trim().ToLowerInvariant();
                if (text is "true" or "yes" or "1" or "y") return true;
                if (text is "false" or "no" or "0" or "n") return false;
                return null;
            default:
                return null;
        }
    }

    public static IReadOnlyList<string> GetTexts(JsonElement root, string? path)
    {
        if (!TryGet(root, path, out var element))
            return Array.Empty<string>();

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var single = NormalizeText(element.GetString());
                return single is null ? Array.Empty<string>() : new[] { single };
            case JsonValueKind.Array:
                var items = new List<string>();
                foreach (var item in element.EnumerateArray())
                {
                    var text = item.ValueKind switch
                    {
                        JsonValueKind.String => NormalizeText(item.GetString()),
                        JsonValueKind.Object => FirstObjectText(item),
                        JsonValueKind.Number => item.GetRawText(),
                        _ => null
                    };
                    if (text is not null)
                        items.Add(text);
                }

                return items;
            default:
                return Array.Empty<string>();
        }
    }

    private static string? FirstObjectText(JsonElement item)
    {
        foreach (var name in new[] { "message", "text", "warning", "description" })
        {
            if (item.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String)
                return NormalizeText(property.GetString());
        }

        return null;
    }

    private static string? NormalizeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
