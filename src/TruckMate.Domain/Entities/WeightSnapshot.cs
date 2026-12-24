using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class WeightSnapshot : AuditableEntity<long>
{
    public long WeighTransactionId { get; private set; }
    public WeighStage WeighStage { get; private set; }

    public string? Cam1ImagePath { get; private set; }
    public string? Cam2ImagePath { get; private set; }
    public string? Cam3ImagePath { get; private set; }
    public string? Cam4ImagePath { get; private set; }

    private WeightSnapshot() { }

    public WeightSnapshot(
        WeighStage weighStage,
        string? cam1ImagePath,
        string? cam2ImagePath,
        string? cam3ImagePath,
        string? cam4ImagePath)
    {
        WeighStage = weighStage;
        Cam1ImagePath = NormalizeOptional(cam1ImagePath);
        Cam2ImagePath = NormalizeOptional(cam2ImagePath);
        Cam3ImagePath = NormalizeOptional(cam3ImagePath);
        Cam4ImagePath = NormalizeOptional(cam4ImagePath);
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}