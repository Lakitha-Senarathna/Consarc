using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class AuditTrail : AuditableEntity<long>
{
    public int? UserId { get; private set; }
    public string ActionType { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }

    private AuditTrail() { }

    public AuditTrail(
        int? userId,
        string actionType,
        string description,
        string? oldValue,
        string? newValue)
    {
        if (userId.HasValue && userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        if (string.IsNullOrWhiteSpace(actionType))
            throw new ArgumentException("Action type is required.", nameof(actionType));

        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Description is required.", nameof(description));

        UserId = userId;
        ActionType = actionType.Trim();
        Description = description.Trim();
        OldValue = string.IsNullOrWhiteSpace(oldValue) ? null : oldValue.Trim();
        NewValue = string.IsNullOrWhiteSpace(newValue) ? null : newValue.Trim();
    }
}
