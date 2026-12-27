namespace TruckMate.Application.Hardware.Lights;

/// <summary>Signal state commanded to the two-side weighbridge traffic light controller.</summary>
public enum TrafficLightSignalState
{
    Unknown = 0,
    /// <summary>No vehicle / idle: both sides RED ("IDLE").</summary>
    AllRed = 1,
    /// <summary>Vehicle on LEFT side: left GREEN, right RED ("LEFT").</summary>
    LeftGreen = 2,
    /// <summary>Vehicle on RIGHT side: right GREEN, left RED ("RIGHT").</summary>
    RightGreen = 3
}

/// <summary>Lifecycle state of the ESP32 serial traffic light connection.</summary>
public enum TrafficLightConnectionState
{
    Disabled = 0,
    Disconnected = 1,
    Connecting = 2,
    Connected = 3,
    ConnectionError = 4
}

/// <summary>Immutable snapshot of the traffic light controller state.</summary>
public sealed record TrafficLightStatus
{
    public static TrafficLightStatus Initial { get; } = new()
    {
        ConnectionState = TrafficLightConnectionState.Disabled,
        ActiveSignal = TrafficLightSignalState.Unknown,
        BaudRate = TrafficLightSettings.DefaultBaudRate
    };

    public TrafficLightConnectionState ConnectionState { get; init; }
    public TrafficLightSignalState ActiveSignal { get; init; }
    public string? PortName { get; init; }
    public int BaudRate { get; init; } = TrafficLightSettings.DefaultBaudRate;
    public string? LastCommandText { get; init; }
    public DateTime? LastUpdatedUtc { get; init; }
    public string? LastError { get; init; }

    public bool IsEnabled => ConnectionState != TrafficLightConnectionState.Disabled;
    public bool IsConnected => ConnectionState == TrafficLightConnectionState.Connected;
}

/// <summary>Per-workstation settings for the ESP32 serial traffic light controller.</summary>
public sealed class TrafficLightSettings
{
    public const int DefaultBaudRate = 115200;

    public static TrafficLightSettings Disabled { get; } = new(false, string.Empty, DefaultBaudRate);

    public TrafficLightSettings(bool isEnabled, string portName, int baudRate = DefaultBaudRate)
    {
        IsEnabled = isEnabled;
        PortName = (portName ?? string.Empty).Trim();
        BaudRate = baudRate > 0 ? baudRate : DefaultBaudRate;
    }

    public bool IsEnabled { get; }
    public string PortName { get; }
    public int BaudRate { get; }
}

public sealed record TrafficLightSettingsLoadResult(TrafficLightSettings Settings, string? Problem)
{
    public static TrafficLightSettingsLoadResult Default { get; } = new(TrafficLightSettings.Disabled, null);
}

public sealed record TrafficLightConfigurationDto(
    bool IsEnabled,
    string PortName,
    int BaudRate,
    string? Problem);

public sealed class TrafficLightConfigurationRequest
{
    public bool IsEnabled { get; init; }
    public string PortName { get; init; } = string.Empty;
    public int BaudRate { get; init; } = TrafficLightSettings.DefaultBaudRate;
}

public sealed record TrafficLightCommandResult(
    bool Success,
    string Message,
    TrafficLightStatus Status);

public static class TrafficLightProtocol
{
    public static string ToSerialCommand(TrafficLightSignalState state) => state switch
    {
        TrafficLightSignalState.LeftGreen => "LEFT",
        TrafficLightSignalState.RightGreen => "RIGHT",
        TrafficLightSignalState.AllRed => "IDLE",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unsupported traffic light signal state.")
    };

    public static string ToDisplayLabel(TrafficLightSignalState state) => state switch
    {
        TrafficLightSignalState.LeftGreen => "Vehicle LEFT (Left Green / Right Red)",
        TrafficLightSignalState.RightGreen => "Vehicle RIGHT (Right Green / Left Red)",
        TrafficLightSignalState.AllRed => "All Red (No Vehicle)",
        _ => "Unknown"
    };
}
