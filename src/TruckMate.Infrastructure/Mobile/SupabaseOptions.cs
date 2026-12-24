namespace TruckMate.Infrastructure.Mobile;

public sealed class SupabaseOptions
{
    public const string SectionName = "Supabase";
    public string Url { get; set; } = string.Empty;
    public string AnonKey { get; set; } = string.Empty;
    public string CompanyAccessId { get; set; } = string.Empty;
    public string CompanySyncKeyHash { get; set; } = string.Empty;
    public bool Enabled { get; set; }
}