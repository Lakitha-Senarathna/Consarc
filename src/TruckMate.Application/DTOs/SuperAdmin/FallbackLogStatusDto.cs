namespace TruckMate.Application.DTOs.SuperAdmin;

public sealed class FallbackLogStatusDto
{
    public bool IsActive { get; init; }
    public int FileCount { get; init; }
    public DateTime? LatestWriteUtc { get; init; }
    public string DirectoryPath { get; init; } = string.Empty;
    public IReadOnlyCollection<string> RecentFiles { get; init; } = Array.Empty<string>();
}
