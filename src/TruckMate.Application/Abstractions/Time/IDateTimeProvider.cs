namespace TruckMate.Application.Abstractions.Time;

public interface IDateTimeProvider
{
    DateTime Now { get; }
    DateTime UtcNow { get; }
}
