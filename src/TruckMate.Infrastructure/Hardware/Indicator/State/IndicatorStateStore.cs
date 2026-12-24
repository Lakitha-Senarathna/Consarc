using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Hardware.Indicator.State;

public sealed class IndicatorStateStore : IIndicatorStateStore
{
    private readonly object _sync = new();

    private IndicatorReading _currentReading = new()
    {
        IndicatorType = IndicatorType.Unknown,
        ParserName = "None",
        Weight = 0,
        DisplayWeight = "0",
        Unit = "kg",
        IsStable = false,
        IsOnline = false,
        DeviceStableFlag = false,
        HealthStatus = IndicatorHealthStatus.Offline,
        RawFrame = string.Empty,
        ReceivedAtUtc = DateTime.MinValue
    };

    private IndicatorConnectionState _currentConnectionState = new()
    {
        HealthStatus = IndicatorHealthStatus.Offline,
        StatusMessage = "Indicator not started.",
        LastUpdatedUtc = DateTime.UtcNow
    };

    public IndicatorReading CurrentReading
    {
        get { lock (_sync) return _currentReading; }
    }

    public IndicatorConnectionState CurrentConnectionState
    {
        get { lock (_sync) return _currentConnectionState; }
    }

    public event EventHandler<IndicatorReading>? ReadingChanged;
    public event EventHandler<IndicatorConnectionState>? ConnectionStateChanged;

    public void SetReading(IndicatorReading reading)
    {
        lock (_sync)
        {
            _currentReading = reading;
        }

        ReadingChanged?.Invoke(this, reading);
    }

    public void SetConnectionState(IndicatorConnectionState state)
    {
        lock (_sync)
        {
            _currentConnectionState = state;
        }

        ConnectionStateChanged?.Invoke(this, state);
    }

    public void MarkReadingUnavailable(IndicatorHealthStatus healthStatus, string statusMessage, string? errorMessage = null)
    {
        IndicatorReading reading;
        IndicatorConnectionState state;
        var now = DateTime.UtcNow;

        lock (_sync)
        {
            _currentReading = new IndicatorReading
            {
                IndicatorType = _currentReading.IndicatorType,
                ParserName = _currentReading.ParserName,
                Weight = _currentReading.Weight,
                DisplayWeight = _currentReading.DisplayWeight,
                Unit = _currentReading.Unit,
                IsStable = false,
                IsOnline = false,
                DeviceStableFlag = false,
                HealthStatus = healthStatus,
                RawFrame = _currentReading.RawFrame,
                StatusToken = _currentReading.StatusToken,
                ReceivedAtUtc = _currentReading.ReceivedAtUtc
            };

            _currentConnectionState = new IndicatorConnectionState
            {
                HealthStatus = healthStatus,
                StatusMessage = statusMessage,
                LastUpdatedUtc = now,
                LastDataReceivedUtc = _currentConnectionState.LastDataReceivedUtc,
                LastErrorMessage = errorMessage
            };

            reading = _currentReading;
            state = _currentConnectionState;
        }

        ReadingChanged?.Invoke(this, reading);
        ConnectionStateChanged?.Invoke(this, state);
    }

    public bool MarkStaleIfOlderThan(TimeSpan maxAge, DateTime nowUtc)
    {
        IndicatorReading reading;
        IndicatorConnectionState state;

        lock (_sync)
        {
            if (_currentReading.HealthStatus == IndicatorHealthStatus.Stale ||
                _currentReading.ReceivedAtUtc == default ||
                nowUtc - _currentReading.ReceivedAtUtc <= maxAge)
            {
                return false;
            }

            _currentReading = new IndicatorReading
            {
                IndicatorType = _currentReading.IndicatorType,
                ParserName = _currentReading.ParserName,
                Weight = _currentReading.Weight,
                DisplayWeight = _currentReading.DisplayWeight,
                Unit = _currentReading.Unit,
                IsStable = false,
                IsOnline = false,
                DeviceStableFlag = false,
                HealthStatus = IndicatorHealthStatus.Stale,
                RawFrame = _currentReading.RawFrame,
                StatusToken = _currentReading.StatusToken,
                ReceivedAtUtc = _currentReading.ReceivedAtUtc
            };

            _currentConnectionState = new IndicatorConnectionState
            {
                HealthStatus = IndicatorHealthStatus.Stale,
                StatusMessage = "Indicator reading is stale.",
                LastUpdatedUtc = nowUtc,
                LastDataReceivedUtc = _currentConnectionState.LastDataReceivedUtc,
                LastErrorMessage = _currentConnectionState.LastErrorMessage
            };

            reading = _currentReading;
            state = _currentConnectionState;
        }

        ReadingChanged?.Invoke(this, reading);
        ConnectionStateChanged?.Invoke(this, state);
        return true;
    }
}
