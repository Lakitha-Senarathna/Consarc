using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class SystemLicense : AuditableEntity<int>
{
    public DateTime InstalledDateUtc { get; private set; }
    public int DurationMonths { get; private set; }

    public DateTime ExpiryDateUtc { get; private set; }

    public bool IsActive { get; private set; }

    public string AuthorizedMachineUuid { get; private set; } = string.Empty;

    private SystemLicense() { }

    public static SystemLicense Create(
        DateTime installedDateUtc,
        int durationMonths,
        string machineUuid)
    {
        if (durationMonths <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMonths));

        if (string.IsNullOrWhiteSpace(machineUuid))
            throw new ArgumentException("Machine UUID is required.");

        var expiry = installedDateUtc.Date.AddMonths(durationMonths);

        return new SystemLicense
        {
            InstalledDateUtc = installedDateUtc.Date,
            DurationMonths = durationMonths,
            ExpiryDateUtc = expiry,
            AuthorizedMachineUuid = machineUuid.Trim(),
            IsActive = true
        };
    }

    public void Update(
        DateTime installedDateUtc,
        int durationMonths,
        string machineUuid)
    {
        if (durationMonths <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMonths));

        var expiry = installedDateUtc.Date.AddMonths(durationMonths);

        InstalledDateUtc = installedDateUtc.Date;
        DurationMonths = durationMonths;
        ExpiryDateUtc = expiry;
        AuthorizedMachineUuid = machineUuid.Trim();
        IsActive = true;
    }

    public bool IsExpired(DateTime utcNow)
    {
        return !IsActive || utcNow.Date > ExpiryDateUtc.Date;
    }

    public bool IsMachineMatched(string currentUuid)
    {
        return string.Equals(
            AuthorizedMachineUuid,
            currentUuid,
            StringComparison.OrdinalIgnoreCase);
    }

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
    }
}