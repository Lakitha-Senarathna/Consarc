using TruckMate.Application.DTOs.Erp;

namespace TruckMate.Application.Features.Erp.Services;

/// <summary>
/// Business rules for the transaction POST mapping that must hold wherever a payload is produced
/// (profile save, preview, automatic outbox creation, regenerate).
/// The Odoo field <c>net_weight</c> is the final net weight after bag and quality deductions, so it must
/// map to <c>FinalNetWeightKilograms</c>. It must never map to <c>NetWeight</c> (scale net, before
/// deductions), and every mapped source must be a field the payload builder really supplies, otherwise the
/// field would silently be omitted from the posted body.
/// </summary>
public static class ErpTransactionMappingValidator
{
    public const string NetWeightRemoteField = "net_weight";
    public const string RequiredNetWeightSource = "FinalNetWeightKilograms";

    public static IReadOnlyList<ErpValidationIssueDto> Validate(
        IReadOnlyDictionary<string, string> mapping,
        IReadOnlyCollection<string> knownSourceFields)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(knownSourceFields);

        var issues = new List<ErpValidationIssueDto>();
        var known = new HashSet<string>(knownSourceFields, StringComparer.OrdinalIgnoreCase);

        foreach (var (remote, source) in mapping)
        {
            if (string.IsNullOrWhiteSpace(source) || !known.Contains(source.Trim()))
            {
                issues.Add(new ErpValidationIssueDto(
                    ErpValidationSeverity.Error,
                    remote,
                    $"Transaction mapping '{remote}' uses unknown TruckMate field '{source}'. Choose a field from the outbound field list."));
            }
        }

        var netWeight = mapping.FirstOrDefault(x =>
            string.Equals(x.Key, NetWeightRemoteField, StringComparison.OrdinalIgnoreCase));

        if (netWeight.Key is null)
        {
            issues.Add(new ErpValidationIssueDto(
                ErpValidationSeverity.Error,
                NetWeightRemoteField,
                $"Transaction mapping must contain '{NetWeightRemoteField}' mapped to {RequiredNetWeightSource}."));
        }
        else if (!string.Equals(netWeight.Value?.Trim(), RequiredNetWeightSource, StringComparison.OrdinalIgnoreCase) &&
                 known.Contains(netWeight.Value?.Trim() ?? string.Empty))
        {
            // Unknown sources are already reported above; this covers real-but-wrong sources such as NetWeight.
            issues.Add(new ErpValidationIssueDto(
                ErpValidationSeverity.Error,
                NetWeightRemoteField,
                $"'{NetWeightRemoteField}' is mapped to '{netWeight.Value}', which is not the final net weight. " +
                $"It must be mapped to {RequiredNetWeightSource} (scale net minus bag and quality deductions)."));
        }

        return issues;
    }
}
