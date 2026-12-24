using TruckMate.Domain.Enums;

namespace TruckMate.Application.Hardware.Models;

public class IndicatorConnectionState
{
    public IndicatorHealthStatus HealthStatus { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public DateTime LastUpdatedUtc { get; init; }
    public DateTime? LastDataReceivedUtc { get; init; }
    public string? LastErrorMessage { get; init; }
}
