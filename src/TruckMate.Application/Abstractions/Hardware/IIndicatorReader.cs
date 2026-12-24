using TruckMate.Application.Hardware.Models;

namespace TruckMate.Application.Abstractions.Hardware;

public interface IIndicatorReader
{
    Task<IndicatorReading> GetCurrentReadingAsync(CancellationToken cancellationToken = default);
    Task<decimal> GetCurrentWeightAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<decimal>> GetWeightSamplesAsync(
        int durationSeconds,
        int samplesPerSecond,
        CancellationToken cancellationToken = default);
}
