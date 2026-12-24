using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Transactions;

public sealed class DirectionOptionDto
{
    public int Id { get; init; }
    public DirectionType DirectionType { get; init; }
    public string DisplayDirection { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}