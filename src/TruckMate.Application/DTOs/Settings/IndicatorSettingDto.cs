using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Settings;

public sealed class IndicatorSettingDto
{
    public bool IsEnabled { get; set; }

    public IndicatorType IndicatorType { get; set; }
    public IndicatorCommunicationMode CommunicationMode { get; set; }
    public IndicatorProtocolProfile ProtocolProfile { get; set; }

    public string? SerialPortName { get; set; }
    public int? BaudRate { get; set; }
    public string? Parity { get; set; }
    public int? DataBits { get; set; }
    public string? StopBits { get; set; }

    public string? IpAddress { get; set; }
    public int? Port { get; set; }

    public int StableHoldMilliseconds { get; set; } = 2000;
    public int ReadTimeoutMilliseconds { get; set; } = 500;
    public int MaxReadingAgeMilliseconds { get; set; } = 3000;
    public int ReconnectDelayMilliseconds { get; set; } = 3000;

    public decimal MinAllowedWeight { get; set; }
    public decimal MaxAllowedWeight { get; set; } = 60000;

    public bool EnableRawLogging { get; set; }
}


//using TruckMate.Domain.Enums;

//namespace TruckMate.Application.DTOs.Settings;

//public sealed class IndicatorSettingDto
//{
//    public int Id { get; set; }
//    public DeviceConnectionType ConnectionType { get; set; }
//    public string? IpAddress { get; set; }
//    public int? TcpPort { get; set; }
//    public string? PortName { get; set; }
//    public int? BaudRate { get; set; }
//    public string StringFormat { get; set; } = string.Empty;
//    public decimal StabilityToleranceKg { get; set; }
//    public int StabilityDurationSeconds { get; set; }
//}

//using TruckMate.Domain.Enums;

//namespace TruckMate.Application.DTOs.Settings;

//public sealed class IndicatorSettingDto
//{
//    public int Id { get; init; }
//    public DeviceConnectionType ConnectionType { get; init; }
//    public string? IpAddress { get; init; }
//    public int? TcpPort { get; init; }
//    public string? PortName { get; init; }
//    public int? BaudRate { get; init; }
//    public string StringFormat { get; init; } = string.Empty;
//    public decimal StabilityToleranceKg { get; init; }
//    public int StabilityDurationSeconds { get; init; }
//}
