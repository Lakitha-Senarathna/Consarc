using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorComponentResolver
{
    IIndicatorTransport CreateTransport(IndicatorSettingDto settings);
    IIndicatorFrameParser CreateParser(IndicatorSettingDto settings);
    IIndicatorStabilityPolicy CreateStabilityPolicy(IndicatorSettingDto settings);
}