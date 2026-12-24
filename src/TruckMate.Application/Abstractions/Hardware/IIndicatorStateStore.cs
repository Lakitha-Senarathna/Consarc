using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorStateStore
{
    IndicatorReading CurrentReading { get; }
    IndicatorConnectionState CurrentConnectionState { get; }

    void SetReading(IndicatorReading reading);
    void SetConnectionState(IndicatorConnectionState state);
    void MarkReadingUnavailable(IndicatorHealthStatus healthStatus, string statusMessage, string? errorMessage = null);
    bool MarkStaleIfOlderThan(TimeSpan maxAge, DateTime nowUtc);

    event EventHandler<IndicatorReading>? ReadingChanged;
    event EventHandler<IndicatorConnectionState>? ConnectionStateChanged;
}
