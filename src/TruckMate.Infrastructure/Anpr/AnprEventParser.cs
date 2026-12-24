using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using TruckMate.Application.Anpr;

namespace TruckMate.Infrastructure.Anpr;

public enum AnprParseKind
{
    /// <summary>A valid ANPR vehicle recognition event with a usable plate.</summary>
    Plate = 0,
    /// <summary>Camera keep-alive (for example Hikvision videoloss/inactive).</summary>
    Heartbeat = 1,
    /// <summary>Valid message that is not an ANPR recognition (other alarms, inactive state).</summary>
    Ignored = 2,
    /// <summary>ANPR event without a licensePlate value.</summary>
    NoPlate = 3,
    /// <summary>ANPR event whose plate is a placeholder (unknown, none) or not a plausible registration.</summary>
    InvalidPlate = 4,
    /// <summary>Payload could not be parsed (broken or hostile XML/JSON).</summary>
    Malformed = 5
}

public readonly record struct AnprParseResult(
    AnprParseKind Kind,
    string? Plate = null,
    string? RawPlate = null,
    int? Confidence = null);

/// <summary>
/// Parses one complete event payload (XML <c>EventNotificationAlert</c> or the JSON equivalent) from a Hikvision ISAPI
/// alert stream. Camera specific, side-effect free, and safe against hostile input: DTDs and external entities are never
/// processed, depth and size are bounded, and nothing here throws on bad data.
/// </summary>
public static class AnprEventParser
{
    private const int MaxJsonDepth = 16;
    private const int MaxXmlCharacters = 1_000_000;

    private static readonly XmlReaderSettings XmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxXmlCharacters,
        MaxCharactersFromEntities = 0,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
        CloseInput = false
    };

    public static AnprParseResult Parse(ReadOnlySpan<byte> payload, string? contentType = null)
    {
        // Whitespace before an XML declaration is illegal XML, but cameras and framing separators produce it: trim it.
        var bytes = TrimLeadingWhitespace(StripUtf8Bom(payload)).ToArray();
        if (bytes.Length == 0)
            return new AnprParseResult(AnprParseKind.Ignored);

        try
        {
            return DetectFormat(bytes, contentType) == PayloadFormat.Json
                ? ParseJson(bytes)
                : ParseXml(bytes);
        }
        catch (Exception ex) when (ex is XmlException or JsonException or InvalidOperationException or ArgumentException)
        {
            return new AnprParseResult(AnprParseKind.Malformed);
        }
    }

    private enum PayloadFormat { Xml, Json }

    private static PayloadFormat DetectFormat(byte[] bytes, string? contentType)
    {
        if (contentType is not null)
        {
            if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
                return PayloadFormat.Json;
            if (contentType.Contains("xml", StringComparison.OrdinalIgnoreCase))
                return PayloadFormat.Xml;
        }

        foreach (var b in bytes)
        {
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                continue;

            return b is (byte)'{' or (byte)'[' ? PayloadFormat.Json : PayloadFormat.Xml;
        }

        return PayloadFormat.Xml;
    }

    // ---- XML -------------------------------------------------------------------------------------------------

    private static AnprParseResult ParseXml(byte[] bytes)
    {
        XDocument document;
        using (var stream = new MemoryStream(bytes, writable: false))
        using (var reader = XmlReader.Create(stream, XmlSettings))
        {
            document = XDocument.Load(reader, LoadOptions.None);
        }

        var root = document.Root;
        if (root is null)
            return new AnprParseResult(AnprParseKind.Malformed);

        // Namespaces differ between firmware versions (http://www.hikvision.com/ver20/XMLSchema, isapi.org/ver20...), so
        // every lookup uses the local name only.
        if (!NameIs(root, "EventNotificationAlert"))
            return new AnprParseResult(AnprParseKind.Ignored);

        return Evaluate(
            ChildText(root, "eventType"),
            ChildText(root, "eventState"),
            () =>
            {
                var anpr = root.Elements().FirstOrDefault(e => NameIs(e, "ANPR"));
                return anpr is null
                    ? (null, null, true)
                    : (ChildText(anpr, "licensePlate"), ChildText(anpr, "confidenceLevel"), false);
            });
    }

    private static bool NameIs(XElement element, string localName) =>
        string.Equals(element.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase);

    private static string? ChildText(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => NameIs(e, localName))?.Value.Trim();

    // ---- JSON ------------------------------------------------------------------------------------------------

    private static AnprParseResult ParseJson(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions
        {
            MaxDepth = MaxJsonDepth,
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return new AnprParseResult(AnprParseKind.Ignored);

        if (TryGetProperty(root, "EventNotificationAlert", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
            root = wrapped;

        return Evaluate(
            GetString(root, "eventType"),
            GetString(root, "eventState"),
            () =>
            {
                if (!TryGetProperty(root, "ANPR", out var anpr) || anpr.ValueKind != JsonValueKind.Object)
                    return (null, null, true);

                return (GetString(anpr, "licensePlate"), GetString(anpr, "confidenceLevel"), false);
            });
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    // ---- shared rules ----------------------------------------------------------------------------------------

    private static AnprParseResult Evaluate(
        string? eventType,
        string? eventState,
        Func<(string? Plate, string? Confidence, bool MissingAnprElement)> readAnpr)
    {
        if (!string.Equals(eventType, "ANPR", StringComparison.OrdinalIgnoreCase))
        {
            // Hikvision keep-alive: eventType videoloss with eventState inactive (some firmware say "heartbeat").
            var isHeartbeat = string.Equals(eventType, "heartbeat", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(eventType, "videoloss", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(eventState, "inactive", StringComparison.OrdinalIgnoreCase));

            return new AnprParseResult(isHeartbeat ? AnprParseKind.Heartbeat : AnprParseKind.Ignored);
        }

        if (string.Equals(eventState, "inactive", StringComparison.OrdinalIgnoreCase))
            return new AnprParseResult(AnprParseKind.Ignored);

        var (rawPlate, rawConfidence, missingAnpr) = readAnpr();
        if (missingAnpr || string.IsNullOrWhiteSpace(rawPlate))
            return new AnprParseResult(AnprParseKind.NoPlate);

        if (!AnprPlateNormalizer.TryNormalize(rawPlate, out var plate))
            return new AnprParseResult(AnprParseKind.InvalidPlate, RawPlate: rawPlate);

        int? confidence = int.TryParse(rawConfidence, out var parsed) && parsed is >= 0 and <= 1000
            ? parsed
            : null;

        return new AnprParseResult(AnprParseKind.Plate, plate, rawPlate, confidence);
    }

    private static ReadOnlySpan<byte> StripUtf8Bom(ReadOnlySpan<byte> payload) =>
        payload.Length >= 3 && payload[0] == 0xEF && payload[1] == 0xBB && payload[2] == 0xBF
            ? payload[3..]
            : payload;

    private static ReadOnlySpan<byte> TrimLeadingWhitespace(ReadOnlySpan<byte> payload)
    {
        var index = 0;
        while (index < payload.Length && IsWhitespace(payload[index]))
            index++;

        return payload[index..];
    }

    private static bool IsWhitespace(byte b) => b == 32 || b == 9 || b == 13 || b == 10;
}
