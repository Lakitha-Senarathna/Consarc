using System.Globalization;

namespace TruckMate.Infrastructure.Pdf;

/// <summary>
/// Transaction timestamps are stored as the operator's local wall-clock time (the "*Utc" column names
/// are historical; <c>IDateTimeProvider.UtcNow</c> returns <c>DateTime.Now</c>). EF materialises them with
/// <see cref="DateTimeKind.Unspecified"/>, and <c>ToLocalTime()</c> on such a value assumes UTC, which shifted
/// PDF times by the UTC offset (+05:30). The stored value is therefore printed exactly as saved, independent
/// of the machine time zone and of the <see cref="DateTime.Kind"/>.
/// </summary>
public static class PdfDateTimeFormatter
{
    public const string DateTimeFormat = "dd-MM-yyyy HH:mm";
    public const string TicketDateTimeFormat = "dd/MM/yyyy HH:mm";
    public const string DateFormat = "dd-MM-yyyy";

    public static string FormatDateTime(DateTime stored) =>
        stored.ToString(DateTimeFormat, CultureInfo.InvariantCulture);

    public static string FormatDateTime(DateTime? stored, string fallback = "-") =>
        stored.HasValue ? FormatDateTime(stored.Value) : fallback;

    public static string FormatTicketDateTime(DateTime stored) =>
        stored.ToString(TicketDateTimeFormat, CultureInfo.InvariantCulture);

    public static string FormatTicketDateTime(DateTime? stored, string fallback = "-") =>
        stored.HasValue ? FormatTicketDateTime(stored.Value) : fallback;

    public static string FormatDate(DateTime? stored, string fallback = "-") =>
        stored.HasValue ? stored.Value.ToString(DateFormat, CultureInfo.InvariantCulture) : fallback;
}
