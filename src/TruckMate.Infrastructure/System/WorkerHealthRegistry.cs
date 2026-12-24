using System.Collections.Concurrent;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.System;

namespace TruckMate.Infrastructure.System;

public sealed class WorkerHealthRegistry : IWorkerHealthRegistry
{
    private static readonly TimeSpan RecentHeartbeatWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RecentErrorWindow = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, WorkerHealthState> _states = new(StringComparer.OrdinalIgnoreCase);

    public void MarkStarted(string workerName, DateTime utcNow)
    {
        var state = GetState(workerName);
        lock (state)
        {
            state.StartedAtUtc = utcNow;
            state.LastHeartbeatUtc = utcNow;
            state.CurrentItem = null;
        }
    }

    public void MarkHeartbeat(string workerName, DateTime utcNow, string? currentItem = null)
    {
        var state = GetState(workerName);
        lock (state)
        {
            state.LastHeartbeatUtc = utcNow;
            state.CurrentItem = string.IsNullOrWhiteSpace(currentItem) ? null : currentItem.Trim();
        }
    }

    public void MarkError(string workerName, DateTime utcNow, Exception exception, string? currentItem = null)
    {
        var state = GetState(workerName);
        lock (state)
        {
            state.LastHeartbeatUtc = utcNow;
            state.LastErrorUtc = utcNow;
            state.LastErrorMessage = exception.Message;
            state.CurrentItem = string.IsNullOrWhiteSpace(currentItem) ? null : currentItem.Trim();
        }
    }

    public IReadOnlyCollection<WorkerHealthSnapshotDto> GetSnapshots(DateTime utcNow)
    {
        return _states
            .OrderBy(x => x.Key)
            .Select(x =>
            {
                lock (x.Value)
                {
                    return new WorkerHealthSnapshotDto(
                        x.Key,
                        x.Value.StartedAtUtc,
                        x.Value.LastHeartbeatUtc,
                        x.Value.LastErrorUtc,
                        x.Value.LastErrorMessage,
                        x.Value.CurrentItem,
                        x.Value.LastHeartbeatUtc.HasValue &&
                            x.Value.LastHeartbeatUtc.Value >= utcNow.Subtract(RecentHeartbeatWindow),
                        x.Value.LastErrorUtc.HasValue &&
                            x.Value.LastErrorUtc.Value >= utcNow.Subtract(RecentErrorWindow));
                }
            })
            .ToList();
    }

    private WorkerHealthState GetState(string workerName)
    {
        if (string.IsNullOrWhiteSpace(workerName))
            throw new ArgumentException("Worker name is required.", nameof(workerName));

        return _states.GetOrAdd(workerName.Trim(), _ => new WorkerHealthState());
    }

    private sealed class WorkerHealthState
    {
        public DateTime? StartedAtUtc { get; set; }
        public DateTime? LastHeartbeatUtc { get; set; }
        public DateTime? LastErrorUtc { get; set; }
        public string? LastErrorMessage { get; set; }
        public string? CurrentItem { get; set; }
    }
}
