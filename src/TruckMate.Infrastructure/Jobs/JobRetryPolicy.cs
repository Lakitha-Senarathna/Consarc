namespace TruckMate.Infrastructure.Jobs;

internal static class JobRetryPolicy
{
    public static TimeSpan GetBackoffDelay(int attempts)
    {
        var seconds = Math.Min(300, Math.Pow(2, Math.Max(0, attempts - 1)) * 10);
        return TimeSpan.FromSeconds(seconds);
    }
}
