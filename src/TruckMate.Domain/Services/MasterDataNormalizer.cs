using System.Text.RegularExpressions;

namespace TruckMate.Domain.Services;

/// <summary>
/// The single rule for deciding whether two typed Supplier/Material NAMES are the same record:
/// trim, collapse every run of whitespace to one space, compare case-insensitively (invariant).
/// It is used for identity/duplicate detection and for text typed by a person. It never changes meaningful
/// punctuation, and codes keep their own rule (trim + upper-case) so codes are not rewritten.
/// </summary>
public static class MasterDataNormalizer
{
    private static readonly Regex WhitespaceRuns = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Trimmed text with every internal whitespace run collapsed to a single space.</summary>
    public static string NormalizeName(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : WhitespaceRuns.Replace(value.Trim(), " ");
    }

    /// <summary>Case-insensitive comparison key for a name.</summary>
    public static string NormalizeNameKey(string? value) => NormalizeName(value).ToUpperInvariant();

    public static bool AreSameName(string? left, string? right) =>
        string.Equals(NormalizeNameKey(left), NormalizeNameKey(right), StringComparison.Ordinal);
}
