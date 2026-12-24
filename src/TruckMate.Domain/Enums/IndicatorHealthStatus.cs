namespace TruckMate.Domain.Enums;

public enum IndicatorHealthStatus
{
    Offline = 0,
    Connecting = 1,
    Online = 2,
    Reconnecting = 3,
    Faulted = 4,
    Degraded = 5,
    Stale = 6
}
