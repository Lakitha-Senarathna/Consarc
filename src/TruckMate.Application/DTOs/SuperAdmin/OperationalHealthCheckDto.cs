namespace TruckMate.Application.DTOs.SuperAdmin;

public sealed class OperationalHealthCheckDto
{
    public string Name { get; init; } = string.Empty;
    public OperationalHealthStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public DateTime CheckedAtUtc { get; init; }
}
