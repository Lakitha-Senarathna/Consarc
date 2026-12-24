using System.IO.Ports;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Hardware.Indicator.Parsers;
using TruckMate.Infrastructure.Hardware.Indicator.Policies;
using TruckMate.Infrastructure.Hardware.Indicator.Transport;

namespace TruckMate.Infrastructure.Hardware.Indicator.Resolvers;

public sealed class IndicatorComponentResolver : IIndicatorComponentResolver
{
    public IIndicatorTransport CreateTransport(IndicatorSettingDto settings)
    {
        return settings.CommunicationMode switch
        {
            IndicatorCommunicationMode.Serial => new SerialIndicatorTransport(
                settings.SerialPortName ?? throw new InvalidOperationException("Serial port name is required."),
                settings.BaudRate ?? 9600,
                ParseParity(settings.Parity),
                settings.DataBits ?? 8,
                ParseStopBits(settings.StopBits),
                settings.ReadTimeoutMilliseconds),

            IndicatorCommunicationMode.Network => new TcpIndicatorTransport(
                settings.IpAddress ?? throw new InvalidOperationException("IP address is required."),
                settings.Port ?? throw new InvalidOperationException("Port is required.")),

            _ => throw new InvalidOperationException("Unsupported communication mode.")
        };
    }

    public IIndicatorFrameParser CreateParser(IndicatorSettingDto settings)
    {
        if (settings.IndicatorType == IndicatorType.In221)
        {
            return settings.ProtocolProfile switch
            {
                IndicatorProtocolProfile.In221RatioToken => new In221RatioTokenFrameParser(),
                IndicatorProtocolProfile.In221HeaderWeightToken => new In221HeaderWeightTokenFrameParser(),
                _ => throw new InvalidOperationException("IN221 requires a valid protocol profile.")
            };
        }

        return settings.IndicatorType switch
        {
            IndicatorType.AveryZm510 => new Zm510FrameParser(),
            IndicatorType.AveryE1205 => new Zm510FrameParser(),
            IndicatorType.Ha168 => new CommaTokenFrameParser(),
            IndicatorType.Lp7516 => new CommaTokenFrameParser(),
            IndicatorType.Avery201 => new CommaTokenFrameParser(),
            IndicatorType.X6 => new X6FrameParser(),
            _ => throw new InvalidOperationException("Unsupported indicator type.")
        };
    }

    public IIndicatorStabilityPolicy CreateStabilityPolicy(IndicatorSettingDto settings)
    {
        return settings.IndicatorType switch
        {
            IndicatorType.Ha168 => new NoStableGatePolicy(),
            IndicatorType.X6 => new NoStableGatePolicy(),

            IndicatorType.Lp7516 => new StableForDurationPolicy(TimeSpan.FromSeconds(2)),
            IndicatorType.Avery201 => new StableForDurationPolicy(TimeSpan.FromSeconds(2)),
            IndicatorType.AveryZm510 => new StableForDurationPolicy(TimeSpan.FromSeconds(2)),
            IndicatorType.AveryE1205 => new StableForDurationPolicy(TimeSpan.FromSeconds(2)),

            IndicatorType.In221 when settings.ProtocolProfile == IndicatorProtocolProfile.In221RatioToken
                => new StableForDurationPolicy(TimeSpan.FromSeconds(1.5)),

            IndicatorType.In221 when settings.ProtocolProfile == IndicatorProtocolProfile.In221HeaderWeightToken
                => new NoStableGatePolicy(),

            _ => new NoStableGatePolicy()
        };
    }

    private static Parity ParseParity(string? value)
    {
        return Enum.TryParse<Parity>(value, true, out var result)
            ? result
            : Parity.None;
    }

    private static StopBits ParseStopBits(string? value)
    {
        return Enum.TryParse<StopBits>(value, true, out var result)
            ? result
            : StopBits.One;
    }
}
