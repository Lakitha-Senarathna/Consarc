namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>
/// Brings a saved configuration from an older mapping schema up to the current one without destroying customer settings:
/// a value is only replaced when it still holds EXACTLY the old default; anything the customer edited is left alone. Paths that
/// are simply invalid are not "fixed" here (guessing could point a weight at the wrong field): the validator reports them and the
/// integration stays blocked until a Super Admin corrects them.
/// <para>
/// Schema 1 -> 2 (Weighbridge API v1 guide): the dispatch record list moved from data.records to data.weighbridge_records;
/// the gross can name an existing record (weight_record_no for Collection, weighbridge_no for Dispatch); the dispatch/collection
/// state errors of the guide (wrong_flow, gate_pass_not_arrived, no_transfer, mismatch, transfer_closed, weighbridge_not_required)
/// are business states that need a person.
/// </para>
/// </summary>
public static class GatePassConfigurationMigrator
{
    private static readonly string[] OldInvalidStateCodes = { "invalid_state" };

    /// <summary>Upgrades <paramref name="configuration"/> in place and returns a note per change (empty: nothing to do).</summary>
    public static IReadOnlyList<string> Upgrade(GatePassConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var notes = new List<string>();
        if (configuration.SchemaVersion >= GatePassConfiguration.CurrentSchemaVersion)
            return notes;

        if (configuration.SchemaVersion < 2)
        {
            if (Same(configuration.Get.RecordsPath, "data.records"))
            {
                configuration.Get.RecordsPath = "data.weighbridge_records";
                notes.Add("GET records path data.records -> data.weighbridge_records.");
            }

            if (string.IsNullOrWhiteSpace(configuration.Collection.GrossRecordField))
            {
                configuration.Collection.GrossRecordField = "weight_record_no";
                notes.Add("Collection gross may now name an existing weight record (weight_record_no).");
            }

            if (string.IsNullOrWhiteSpace(configuration.Dispatch.GrossRecordField))
            {
                configuration.Dispatch.GrossRecordField = "weighbridge_no";
                notes.Add("Dispatch gross may now name the chosen record (weighbridge_no).");
            }

            if (configuration.Responses.InvalidStateCodes.Count == OldInvalidStateCodes.Length &&
                configuration.Responses.InvalidStateCodes.Zip(OldInvalidStateCodes, Same).All(x => x))
            {
                configuration.Responses.InvalidStateCodes = new GatePassResponseConventions().InvalidStateCodes;
                notes.Add("Business-state error codes extended with the guide's 409 codes.");
            }

            if (string.IsNullOrWhiteSpace(configuration.LookupGatePassParameter))
                configuration.LookupGatePassParameter = "gate_pass_no";

            if (configuration.Get.SelectableRecordStates.Count == 0 && string.IsNullOrWhiteSpace(configuration.Get.RecordItemNumberPath))
            {
                configuration.Get.RecordItemNumberPath = "weighbridge_no";
                configuration.Get.RecordItemStatePath = "state";
                configuration.Get.SelectableRecordStates = new List<string> { "draft" };
            }
        }

        configuration.SchemaVersion = GatePassConfiguration.CurrentSchemaVersion;
        if (notes.Count == 0)
            notes.Add("Mapping schema marked as version " + GatePassConfiguration.CurrentSchemaVersion + " (no value needed changing).");

        return notes;
    }

    private static bool Same(string? left, string? right) => string.Equals(left?.Trim(), right?.Trim(), StringComparison.Ordinal);
}
