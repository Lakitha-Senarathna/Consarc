using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class HardwareLog : AuditableEntity<long>
{
    public string DeviceType { get; private set; } = string.Empty;
    public HardwareActionType ActionType { get; private set; }
    public string? Description { get; private set; }

    private HardwareLog() { }

    public HardwareLog(string deviceType, HardwareActionType actionType, string? description)
    {
        if (string.IsNullOrWhiteSpace(deviceType))
            throw new ArgumentException("Device type is required.", nameof(deviceType));

        DeviceType = deviceType.Trim();
        ActionType = actionType;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }
}