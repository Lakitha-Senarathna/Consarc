using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class SuperAdminAccessState : AuditableEntity<int>
{
    public int FailedAttempts { get; private set; }
    public DateTime? LockedUntilUtc { get; private set; }

    private SuperAdminAccessState() { }

    public static SuperAdminAccessState Create()
    {
        return new SuperAdminAccessState
        {
            FailedAttempts = 0
        };
    }

    public bool IsLocked(DateTime utcNow)
    {
        return LockedUntilUtc.HasValue && LockedUntilUtc.Value > utcNow;
    }

    public void RegisterFailedAttempt(int maxAttempts, int lockoutHours, DateTime utcNow)
    {
        if (maxAttempts <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        if (lockoutHours <= 0)
            throw new ArgumentOutOfRangeException(nameof(lockoutHours));

        FailedAttempts++;

        if (FailedAttempts >= maxAttempts)
        {
            LockedUntilUtc = utcNow.AddHours(lockoutHours);
            FailedAttempts = 0;
        }
    }

    public void Reset()
    {
        FailedAttempts = 0;
        LockedUntilUtc = null;
    }
}