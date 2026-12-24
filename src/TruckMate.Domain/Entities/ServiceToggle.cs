using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class ServiceToggle : AuditableEntity<int>
{
    public FeatureToggleType Feature { get; private set; }
    public bool IsEnabled { get; private set; }

    private ServiceToggle() { }

    public ServiceToggle(FeatureToggleType feature, bool isEnabled)
    {
        Feature = feature;
        IsEnabled = isEnabled;
    }

    public void SetEnabled(bool isEnabled)
    {
        IsEnabled = isEnabled;
    }
}