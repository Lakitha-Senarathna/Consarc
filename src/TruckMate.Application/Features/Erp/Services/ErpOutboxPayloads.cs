namespace TruckMate.Application.Features.Erp.Services;

/// <summary>
/// Markers for outbox rows that were queued for a completed weighing but whose ERP payload could not be
/// generated because the ERP configuration (for example the transaction mapping) is invalid.
/// Such a row is stored PermanentlyFailed with a placeholder body so the local weighing is never blocked and
/// the problem is visible in the ERP queue and the Odoo Sync badge. The placeholder is never a valid ERP body:
/// retry is refused for it, the sender refuses it, and only Regenerate (after the configuration is fixed)
/// replaces it with a real payload built from the stored canonical snapshot.
/// </summary>
public static class ErpOutboxPayloads
{
    public const string PayloadNotGenerated = "{\"truckmate\":\"erp_payload_not_generated\"}";

    public const string ConfigurationErrorPrefix = "ERP configuration error:";

    public const string RegenerateRequiredMessage =
        "The ERP payload for this transaction could not be generated because the ERP configuration is invalid. " +
        "A Super Admin must correct the transaction mapping (net_weight -> FinalNetWeightKilograms) and use Regenerate.";

    public static bool IsPayloadNotGenerated(string? payloadSnapshot) =>
        string.Equals(payloadSnapshot?.Trim(), PayloadNotGenerated, StringComparison.Ordinal);
}
