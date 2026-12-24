using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;

namespace TruckMate.Infrastructure.Hardware.Indicator;

public sealed class IndicatorStateReader : IIndicatorReader
{
    private readonly IIndicatorStateStore _stateStore;

    public IndicatorStateReader(IIndicatorStateStore stateStore)
    {
        _stateStore = stateStore;
    }

    public Task<IndicatorReading> GetCurrentReadingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_stateStore.CurrentReading);
    }

    public Task<decimal> GetCurrentWeightAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_stateStore.CurrentReading.Weight);
    }

    public async Task<IReadOnlyCollection<decimal>> GetWeightSamplesAsync(
        int durationSeconds,
        int samplesPerSecond,
        CancellationToken cancellationToken = default)
    {
        if (durationSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));

        if (samplesPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(samplesPerSecond));

        var sampleCount = checked(durationSeconds * samplesPerSecond);
        var delay = TimeSpan.FromMilliseconds(1000d / samplesPerSecond);
        var samples = new decimal[sampleCount];

        for (var i = 0; i < sampleCount; i++)
        {
            samples[i] = _stateStore.CurrentReading.Weight;

            if (i < sampleCount - 1)
                await Task.Delay(delay, cancellationToken);
        }

        return samples;
    }
}
