using TruckMate.Application.DTOs.System;

namespace TruckMate.Application.Abstractions.System;

public interface IWorkerHealthRegistry
{
    void MarkStarted(string workerName, DateTime utcNow);
    void MarkHeartbeat(string workerName, DateTime utcNow, string? currentItem = null);
    void MarkError(string workerName, DateTime utcNow, Exception exception, string? currentItem = null);
    IReadOnlyCollection<WorkerHealthSnapshotDto> GetSnapshots(DateTime utcNow);
}
