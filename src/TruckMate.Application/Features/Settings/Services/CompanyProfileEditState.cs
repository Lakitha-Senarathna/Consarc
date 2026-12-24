using TruckMate.Application.DTOs.Settings;

namespace TruckMate.Application.Features.Settings.Services;

/// <summary>
/// Load/save guard for the Company Profile page. The page may only save after the persisted profile has been loaded
/// into the form, otherwise a form that still holds blank defaults could overwrite the stored name, address, logo,
/// header and footer. A failed load keeps Save disabled until a later load succeeds.
/// </summary>
public sealed class CompanyProfileEditState
{
    public const string LoadingMessage = "Loading company profile...";
    public const string LoadFailedMessage = "The company profile could not be loaded, so saving is disabled. Use Reload to try again.";

    public bool IsLoading { get; private set; }

    public bool IsLoaded { get; private set; }

    public bool LoadFailed { get; private set; }

    public bool CanSave => IsLoaded && !IsLoading && !LoadFailed;

    public string StatusMessage => IsLoading
        ? LoadingMessage
        : LoadFailed
            ? LoadFailedMessage
            : string.Empty;

    public void BeginLoad()
    {
        IsLoading = true;
        IsLoaded = false;
        LoadFailed = false;
    }

    public void CompleteLoad()
    {
        IsLoading = false;
        IsLoaded = true;
        LoadFailed = false;
    }

    public void FailLoad()
    {
        IsLoading = false;
        IsLoaded = false;
        LoadFailed = true;
    }

    /// <summary>
    /// Builds the DTO to persist from the form values. The profile Id comes from the loaded profile, text is trimmed and
    /// empty optional values become null (matching how the service and entity treat them).
    /// </summary>
    public static CompanyProfileDto BuildSaveDto(
        int id,
        string? name,
        string? address,
        string? contact,
        string? headerText,
        string? footerText,
        string? logoPath)
    {
        return new CompanyProfileDto
        {
            Id = id,
            Name = name?.Trim() ?? string.Empty,
            Address = address?.Trim() ?? string.Empty,
            Contact = contact?.Trim() ?? string.Empty,
            HeaderText = string.IsNullOrWhiteSpace(headerText) ? null : headerText.Trim(),
            FooterText = string.IsNullOrWhiteSpace(footerText) ? null : footerText.Trim(),
            LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath.Trim()
        };
    }
}
