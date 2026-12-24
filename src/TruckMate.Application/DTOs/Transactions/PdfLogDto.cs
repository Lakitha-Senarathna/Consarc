using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Transactions;

public sealed class PdfLogDto
{
    public long Id { get; init; }
    public string FilePath { get; init; } = string.Empty;
    public PdfVersionType VersionType { get; init; }
}