namespace TruckMate.Application.DTOs.Settings;

public sealed class CompanyProfileDto
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public string? Contact { get; init; }
    public string? LogoPath { get; init; }
    public string? HeaderText { get; init; }
    public string? FooterText { get; init; }
}
