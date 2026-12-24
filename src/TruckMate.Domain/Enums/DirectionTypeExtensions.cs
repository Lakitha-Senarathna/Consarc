namespace TruckMate.Domain.Enums;

/// <summary>Operator-facing text for the stored direction (GR = IN, GD = OUT, IT = Internal Transfer).</summary>
public static class DirectionTypeExtensions
{
    public const string InternalTransferText = "INTERNAL TRANSFER";

    public static string ToDisplayText(this DirectionType direction) => direction switch
    {
        DirectionType.GR => "IN",
        DirectionType.GD => "OUT",
        DirectionType.IT => InternalTransferText,
        _ => direction.ToString()
    };

    /// <summary>Maps the stored code ("GR", "GD", "IT") to its display text; any other text is returned unchanged.</summary>
    public static string ToDisplayText(string? directionCode)
    {
        if (string.IsNullOrWhiteSpace(directionCode))
            return string.Empty;

        return Enum.TryParse<DirectionType>(directionCode.Trim(), ignoreCase: true, out var direction) &&
               Enum.IsDefined(direction)
            ? direction.ToDisplayText()
            : directionCode.Trim();
    }
}
