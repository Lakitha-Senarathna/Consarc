namespace TruckMate.Application.Abstractions.Time;

public interface ISriLankaTimeZoneConverter
{
    DateTime ToSriLankaTime(DateTime dateTime);
}
