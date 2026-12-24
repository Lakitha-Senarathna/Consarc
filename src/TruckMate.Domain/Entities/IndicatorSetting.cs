using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class IndicatorSetting : AuditableEntity<int>
{
    public int SingletonKey { get; private set; } = 1;
    public bool IsEnabled { get; private set; }

    public IndicatorType IndicatorType { get; private set; }
    public IndicatorCommunicationMode CommunicationMode { get; private set; }
    public IndicatorProtocolProfile ProtocolProfile { get; private set; }

    public string? SerialPortName { get; private set; }
    public int? BaudRate { get; private set; }
    public string? Parity { get; private set; }
    public int? DataBits { get; private set; }
    public string? StopBits { get; private set; }

    public string? IpAddress { get; private set; }
    public int? Port { get; private set; }

    public int StableHoldMilliseconds { get; private set; }
    public int ReadTimeoutMilliseconds { get; private set; }
    public int MaxReadingAgeMilliseconds { get; private set; }
    public int ReconnectDelayMilliseconds { get; private set; }

    public decimal MinAllowedWeight { get; private set; }
    public decimal MaxAllowedWeight { get; private set; }

    public bool EnableRawLogging { get; private set; }

    private IndicatorSetting()
    {
    }

    public IndicatorSetting(
        bool isEnabled,
        IndicatorType indicatorType,
        IndicatorCommunicationMode communicationMode,
        IndicatorProtocolProfile protocolProfile,
        string? serialPortName,
        int? baudRate,
        string? parity,
        int? dataBits,
        string? stopBits,
        string? ipAddress,
        int? port,
        int stableHoldMilliseconds,
        int readTimeoutMilliseconds,
        int maxReadingAgeMilliseconds,
        int reconnectDelayMilliseconds,
        decimal minAllowedWeight,
        decimal maxAllowedWeight,
        bool enableRawLogging)
    {
        Update(
            isEnabled,
            indicatorType,
            communicationMode,
            protocolProfile,
            serialPortName,
            baudRate,
            parity,
            dataBits,
            stopBits,
            ipAddress,
            port,
            stableHoldMilliseconds,
            readTimeoutMilliseconds,
            maxReadingAgeMilliseconds,
            reconnectDelayMilliseconds,
            minAllowedWeight,
            maxAllowedWeight,
            enableRawLogging);
    }

    public void Update(
        bool isEnabled,
        IndicatorType indicatorType,
        IndicatorCommunicationMode communicationMode,
        IndicatorProtocolProfile protocolProfile,
        string? serialPortName,
        int? baudRate,
        string? parity,
        int? dataBits,
        string? stopBits,
        string? ipAddress,
        int? port,
        int stableHoldMilliseconds,
        int readTimeoutMilliseconds,
        int maxReadingAgeMilliseconds,
        int reconnectDelayMilliseconds,
        decimal minAllowedWeight,
        decimal maxAllowedWeight,
        bool enableRawLogging)
    {
        if (isEnabled && communicationMode == IndicatorCommunicationMode.Serial)
        {
            if (string.IsNullOrWhiteSpace(serialPortName))
                throw new ArgumentException("Serial port name is required.", nameof(serialPortName));

            if (baudRate is null or <= 0)
                throw new ArgumentOutOfRangeException(nameof(baudRate));
        }

        if (isEnabled && communicationMode == IndicatorCommunicationMode.Network)
        {
            if (string.IsNullOrWhiteSpace(ipAddress))
                throw new ArgumentException("IP address is required.", nameof(ipAddress));

            if (port is null or <= 0 or > 65535)
                throw new ArgumentOutOfRangeException(nameof(port));
        }

        if (stableHoldMilliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(stableHoldMilliseconds));

        if (readTimeoutMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(readTimeoutMilliseconds));

        if (maxReadingAgeMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxReadingAgeMilliseconds));

        if (reconnectDelayMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(reconnectDelayMilliseconds));

        if (minAllowedWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(minAllowedWeight));

        if (maxAllowedWeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxAllowedWeight));

        if (minAllowedWeight > maxAllowedWeight)
            throw new ArgumentException("Minimum allowed weight cannot be greater than maximum allowed weight.");

        IsEnabled = isEnabled;
        IndicatorType = indicatorType;
        CommunicationMode = communicationMode;
        ProtocolProfile = protocolProfile;

        SerialPortName = string.IsNullOrWhiteSpace(serialPortName) ? null : serialPortName.Trim();
        BaudRate = baudRate;
        Parity = string.IsNullOrWhiteSpace(parity) ? null : parity.Trim();
        DataBits = dataBits;
        StopBits = string.IsNullOrWhiteSpace(stopBits) ? null : stopBits.Trim();

        IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress.Trim();
        Port = port;

        StableHoldMilliseconds = stableHoldMilliseconds;
        ReadTimeoutMilliseconds = readTimeoutMilliseconds;
        MaxReadingAgeMilliseconds = maxReadingAgeMilliseconds;
        ReconnectDelayMilliseconds = reconnectDelayMilliseconds;

        MinAllowedWeight = minAllowedWeight;
        MaxAllowedWeight = maxAllowedWeight;

        EnableRawLogging = enableRawLogging;
    }
}

//using TruckMate.Domain.Common;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Domain.Entities;

//public sealed class IndicatorSetting : AuditableEntity<int>
//{
//    public DeviceConnectionType ConnectionType { get; private set; }
//    public string? IpAddress { get; private set; }
//    public int? TcpPort { get; private set; }
//    public string? PortName { get; private set; }
//    public int? BaudRate { get; private set; }
//    public string StringFormat { get; private set; } = string.Empty;
//    public decimal StabilityToleranceKg { get; private set; }
//    public int StabilityDurationSeconds { get; private set; }

//    private IndicatorSetting() { }

//    public IndicatorSetting(
//        DeviceConnectionType connectionType,
//        string? ipAddress,
//        int? tcpPort,
//        string? portName,
//        int? baudRate,
//        string stringFormat,
//        decimal stabilityToleranceKg,
//        int stabilityDurationSeconds)
//    {
//        Update(connectionType, ipAddress, tcpPort, portName, baudRate, stringFormat, stabilityToleranceKg, stabilityDurationSeconds);
//    }

//    public void Update(
//        DeviceConnectionType connectionType,
//        string? ipAddress,
//        int? tcpPort,
//        string? portName,
//        int? baudRate,
//        string stringFormat,
//        decimal stabilityToleranceKg,
//        int stabilityDurationSeconds)
//    {
//        if (string.IsNullOrWhiteSpace(stringFormat))
//            throw new ArgumentException("String format is required.", nameof(stringFormat));

//        if (stabilityToleranceKg < 0)
//            throw new ArgumentOutOfRangeException(nameof(stabilityToleranceKg));

//        if (stabilityDurationSeconds <= 0)
//            throw new ArgumentOutOfRangeException(nameof(stabilityDurationSeconds));

//        ConnectionType = connectionType;
//        IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress.Trim();
//        TcpPort = tcpPort;
//        PortName = string.IsNullOrWhiteSpace(portName) ? null : portName.Trim();
//        BaudRate = baudRate;
//        StringFormat = stringFormat.Trim();
//        StabilityToleranceKg = stabilityToleranceKg;
//        StabilityDurationSeconds = stabilityDurationSeconds;
//    }
//}
