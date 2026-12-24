namespace TruckMate.Application.DTOs.System;

public sealed record WorkerHealthSnapshotDto(
    string WorkerName,
    DateTime? StartedAtUtc,
    DateTime? LastHeartbeatUtc,
    DateTime? LastErrorUtc,
    string? LastErrorMessage,
    string? CurrentItem,
    bool HasRecentHeartbeat,
    bool HasRecentError);
