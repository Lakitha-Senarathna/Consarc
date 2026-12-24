using TruckMate.Domain.Enums;

namespace TruckMate.Application.Hardware.Models;

public class IndicatorReading
{
    public IndicatorType IndicatorType { get; init; }
    public string ParserName { get; init; } = string.Empty;

    public decimal Weight { get; init; }
    public string DisplayWeight { get; init; } = "0";
    public string Unit { get; init; } = "kg";

    public bool IsStable { get; init; }
    public bool IsOnline { get; init; }
    public bool DeviceStableFlag { get; init; }
    public IndicatorHealthStatus HealthStatus { get; init; } = IndicatorHealthStatus.Offline;

    public string RawFrame { get; init; } = string.Empty;
    public string? StatusToken { get; init; }

    public DateTime ReceivedAtUtc { get; init; }

    public bool IsFresh(TimeSpan maxAge, DateTime? nowUtc = null)
    {
        if (ReceivedAtUtc == default)
            return false;

        return (nowUtc ?? DateTime.UtcNow) - ReceivedAtUtc <= maxAge;
    }
}
