namespace TruckMate.Application.Hardware.Models;

public class IndicatorParseResult
{
    public string RawFrame { get; init; } = string.Empty;
    public decimal Weight { get; init; }
    public string DisplayWeight { get; init; } = "0";
    public string Unit { get; init; } = "kg";

    public bool? DeviceStableFlag { get; init; }
    public string? StatusToken { get; init; }
    public string? SecondaryToken { get; init; }

    public DateTime ReceivedAtUtc { get; init; }
}
