using System.Globalization;
using System.Text.RegularExpressions;

namespace TruckMate.Application.Common;

/// <summary>
/// One explicit, culture-independent rule for decimal values typed into weighing and master-data fields
/// (quality percentage, quality kilograms, bag unit weight in grams).
/// <para>
/// Accepted: digits with at most one decimal separator, either '.' or ',' (so <c>2.5</c>, <c>2,5</c>,
/// <c>25</c>, <c>0.1</c>, <c>.5</c>). Surrounding whitespace is ignored.
/// </para>
/// <para>
/// Rejected: thousands/group separators, mixed or repeated separators (<c>1,234.5</c>, <c>1.234.5</c>,
/// <c>1,2,3</c>), signs, exponents, letters, and the ambiguous <c>d,ddd</c> shape (a comma followed by exactly
/// three digits, e.g. <c>2,500</c>), which could be read as either 2.5 or 2500. A '.' followed by three digits
/// is unambiguous (<c>0.125</c>). The current culture is never consulted, so <c>2,5</c> can never become 25.
/// </para>
/// </summary>
public static partial class InputDecimalParser
{
    public const string FormatHint = "Use digits with one decimal separator, for example 2.5 or 2,5 (no thousands separators).";

    [GeneratedRegex("^(?<int>[0-9]*)(?:(?<sep>[.,])(?<frac>[0-9]+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool TryParse(string? text, out decimal value)
    {
        return TryParse(text, out value, out _);
    }

    public static bool TryParse(string? text, out decimal value, out string? error)
    {
        value = 0m;
        error = null;

        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            error = "A value is required.";
            return false;
        }

        var match = Pattern().Match(trimmed);
        if (!match.Success)
        {
            error = $"'{trimmed}' is not a valid number. {FormatHint}";
            return false;
        }

        var integerPart = match.Groups["int"].Value;
        var separator = match.Groups["sep"].Value;
        var fraction = match.Groups["frac"].Value;

        if (integerPart.Length == 0 && fraction.Length == 0)
        {
            error = $"'{trimmed}' is not a valid number. {FormatHint}";
            return false;
        }

        if (separator == "," && fraction.Length == 3)
        {
            error = $"'{trimmed}' is ambiguous (decimal comma or thousands separator). Use a dot for decimals, for example 2.500.";
            return false;
        }

        var normalized = fraction.Length == 0
            ? integerPart
            : $"{(integerPart.Length == 0 ? "0" : integerPart)}.{fraction}";

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            error = $"'{trimmed}' is too large or not a valid number.";
            return false;
        }

        return true;
    }
}
