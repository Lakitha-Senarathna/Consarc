using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Hardware.Indicator;

public sealed class MockIndicatorReader : IIndicatorReader
{
    public Task<IndicatorReading> GetCurrentReadingAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new IndicatorReading
        {
            IndicatorType = IndicatorType.Unknown,
            ParserName = "Mock",
            Weight = 0m,
            DisplayWeight = "0",
            Unit = "kg",
            IsStable = true,
            IsOnline = true,
            HealthStatus = IndicatorHealthStatus.Online,
            ReceivedAtUtc = DateTime.UtcNow
        });
    }

    public Task<decimal> GetCurrentWeightAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(0m);
    }

    public Task<IReadOnlyCollection<decimal>> GetWeightSamplesAsync(
        int durationSeconds,
        int samplesPerSecond,
        CancellationToken cancellationToken = default)
    {
        if (durationSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));

        if (samplesPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(samplesPerSecond));

        var count = durationSeconds * samplesPerSecond;
        IReadOnlyCollection<decimal> samples = Enumerable.Repeat(0m, count).ToArray();
        return Task.FromResult(samples);
    }
}
