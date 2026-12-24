namespace TruckMate.Domain.Enums;

public enum HardwareActionType
{
    LeftGreen = 1,
    RightGreen = 2,
    LeftOpen = 3,
    RightOpen = 4,
    LeftClose = 5,
    RightClose = 6,
    AllRed = 7,
    Heartbeat = 8,
    Connected = 9,
    Disconnected = 10,
    Faulted = 11,
    ParseFailure = 12,
    StaleReading = 13,
    ReconnectAttempt = 14,
    Reconnected = 15,
    Degraded = 16
}
