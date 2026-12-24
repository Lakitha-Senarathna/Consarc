using TruckMate.Application.Abstractions.Time;

namespace TruckMate.Infrastructure.Time;

public sealed class SriLankaTimeZoneConverter : ISriLankaTimeZoneConverter
{
    private static readonly TimeSpan SriLankaOffset = TimeSpan.FromHours(5.5);

    public DateTime ToSriLankaTime(DateTime dateTime)
    {
        if (dateTime.Kind == DateTimeKind.Local)
            return dateTime;

        if (dateTime.Kind == DateTimeKind.Utc)
            return dateTime.Add(SriLankaOffset);

        return dateTime;
    }
}
