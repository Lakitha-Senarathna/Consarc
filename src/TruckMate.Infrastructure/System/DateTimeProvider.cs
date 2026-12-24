using TruckMate.Application.Abstractions.Time;

namespace TruckMate.Infrastructure.System;

public sealed class DateTimeProvider : IDateTimeProvider
{
    public DateTime Now => DateTime.Now;

    public DateTime UtcNow => DateTime.Now;
}
