namespace TruckMate.Application.Features.Erp.Services;

/// <summary>
/// Raised while building an ERP master-data preview when the failure reason is safe and useful to show
/// to the user (for example the record ceiling being exceeded). The message is surfaced as the preview error.
/// </summary>
public sealed class ErpMasterDataPreviewException : InvalidOperationException
{
    public ErpMasterDataPreviewException(string message)
        : base(message)
    {
    }
}
