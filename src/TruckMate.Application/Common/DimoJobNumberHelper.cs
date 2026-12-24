using System.Text.RegularExpressions;

namespace TruckMate.Application.Common;

public static partial class DimoJobNumberHelper
{
    public const string Prefix = "10104901/SF/";
    public const string DefaultFinancialYear = "27";

    public static bool TryBuild(
        string? financialYear,
        string? runningNumber,
        out string? fullJobNo,
        out string? error)
    {
        fullJobNo = null;
        error = null;

        financialYear = NormalizeFinancialYear(financialYear);
        runningNumber = NormalizeRunningNumber(runningNumber);

        // Job No is optional.
        if (string.IsNullOrWhiteSpace(runningNumber))
            return true;

        if (!IsValidFinancialYear(financialYear))
        {
            error = "Job No financial year must be 2 digits. Example: 27.";
            return false;
        }

        if (!IsValidRunningNumber(runningNumber))
        {
            error = "Job No must start with Z and contain 4 or 5 digits. Example: Z1234 or Z12345.";
            return false;
        }

        fullJobNo = $"{Prefix}{financialYear}/{runningNumber}";
        return true;
    }

    public static string NormalizeFinancialYear(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? DefaultFinancialYear
            : value.Trim();
    }

    public static string NormalizeRunningNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.Trim().ToUpperInvariant();

        if (!text.StartsWith("Z", StringComparison.OrdinalIgnoreCase))
            text = "Z" + text;

        return text;
    }

    public static bool IsValidFinancialYear(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               FinancialYearRegex().IsMatch(value.Trim());
    }

    public static bool IsValidRunningNumber(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               RunningNumberRegex().IsMatch(value.Trim().ToUpperInvariant());
    }

    public static string NormalizeFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return string.Empty;

        var text = filter.Trim().ToUpperInvariant();

        if (text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return text;

        if (Regex.IsMatch(text, @"^\d{2}/Z\d{4,5}$"))
            return Prefix + text;

        if (Regex.IsMatch(text, @"^Z\d{4,5}$"))
            return Prefix + DefaultFinancialYear + "/" + text;

        if (Regex.IsMatch(text, @"^\d{4,5}$"))
            return Prefix + DefaultFinancialYear + "/Z" + text;

        return text;
    }

    public static void SplitForDisplay(string? fullJobNo, out string financialYear, out string runningNumber)
    {
        financialYear = DefaultFinancialYear;
        runningNumber = string.Empty;

        if (string.IsNullOrWhiteSpace(fullJobNo))
            return;

        var text = fullJobNo.Trim().ToUpperInvariant();

        if (text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            text = text[Prefix.Length..];

        var parts = text.Split('/');
        if (parts.Length == 2)
        {
            financialYear = parts[0];
            runningNumber = parts[1];
        }
    }

    [GeneratedRegex(@"^\d{2}$")]
    private static partial Regex FinancialYearRegex();

    [GeneratedRegex(@"^Z\d{4,5}$")]
    private static partial Regex RunningNumberRegex();
}