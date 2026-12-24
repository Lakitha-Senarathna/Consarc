using System.Text;
using TruckMate.Domain.ValueObjects;

namespace TruckMate.Application.Anpr;

/// <summary>
/// Turns a raw licence plate string from the camera into a vehicle number the operator screen can use.
/// Reuses the project's vehicle number normalisation (<see cref="VehicleNumber.Normalize"/>: trim + upper-case) and
/// only adds camera-specific safety checks. Hyphens and spaces inside a registration are preserved.
/// </summary>
public static class AnprPlateNormalizer
{
    public const int MinLength = 3;
    public const int MaxLength = 20;

    // Values cameras emit when no plate could be read. Compared after normalisation, with separators removed.
    private static readonly HashSet<string> PlaceholderValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "UNKNOWN", "UNRECOGNIZED", "UNRECOGNISED", "NONE", "NULL", "NIL", "NA", "NOPLATE", "UNDEFINED", "EMPTY",
        "NOTAVAILABLE", "NOLICENSEPLATE", "NOLICENCEPLATE"
    };

    public static bool TryNormalize(string? rawPlate, out string plate)
    {
        plate = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPlate))
            return false;

        var collapsed = CollapseWhitespace(rawPlate);
        if (collapsed.Length < MinLength || collapsed.Length > MaxLength)
            return false;

        var hasLetterOrDigit = false;
        foreach (var ch in collapsed)
        {
            if (char.IsLetterOrDigit(ch))
            {
                hasLetterOrDigit = true;
                continue;
            }

            if (ch is ' ' or '-')
                continue;

            // Any other character (control characters, markup, punctuation) means the value is not a plate.
            return false;
        }

        if (!hasLetterOrDigit)
            return false;

        var normalized = VehicleNumber.Normalize(collapsed);
        var comparable = normalized.Replace(" ", string.Empty).Replace("-", string.Empty);
        if (PlaceholderValues.Contains(comparable))
            return false;

        plate = normalized;
        return true;
    }

    /// <summary>Normalises a value that may already be on the operator screen, for comparison only.</summary>
    public static string NormalizeForComparison(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : VehicleNumber.Normalize(CollapseWhitespace(value));

    private static string CollapseWhitespace(string value)
    {
        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;

        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && builder.Length > 0)
                builder.Append(' ');

            pendingSpace = false;
            builder.Append(ch);
        }

        return builder.ToString();
    }
}
