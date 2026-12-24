using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class CompanyProfile : AuditableEntity<int>
{
    public int SingletonKey { get; private set; } = 1;
    public string Name { get; private set; } = string.Empty;
    public string Address { get; private set; } = string.Empty;
    public string? Contact { get; private set; }
    public string? LogoPath { get; private set; }
    public string? HeaderText { get; private set; }
    public string? FooterText { get; private set; }

    private CompanyProfile() { }

    public CompanyProfile(
        string name,
        string address,
        string? contact,
        string? logoPath,
        string? headerText,
        string? footerText)
    {
        SetName(name);
        SetAddress(address);
        Contact = NormalizeOptional(contact);
        LogoPath = NormalizeOptional(logoPath);
        HeaderText = NormalizeOptional(headerText);
        FooterText = NormalizeOptional(footerText);
    }

    public void Update(
        string name,
        string address,
        string? contact,
        string? logoPath,
        string? headerText,
        string? footerText)
    {
        SetName(name);
        SetAddress(address);
        Contact = NormalizeOptional(contact);
        LogoPath = NormalizeOptional(logoPath);
        HeaderText = NormalizeOptional(headerText);
        FooterText = NormalizeOptional(footerText);
    }

    private void SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Company name is required.", nameof(name));

        Name = name.Trim();
    }

    private void SetAddress(string address)
    {
        Address = string.IsNullOrWhiteSpace(address) ? string.Empty : address.Trim();
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
