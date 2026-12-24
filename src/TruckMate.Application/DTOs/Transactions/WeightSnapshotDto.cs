using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Transactions;

public sealed class WeightSnapshotDto
{
    public long Id { get; init; }
    public WeighStage WeighStage { get; init; }
    public string? Cam1ImagePath { get; init; }
    public string? Cam2ImagePath { get; init; }
    public string? Cam3ImagePath { get; init; }
    public string? Cam4ImagePath { get; init; }
}