using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpTransactionPayloadBuilder
{
    private static readonly HashSet<string> FinalNetFields =
        new(["FinalNetWeightKilograms", "FinalNetWeight"], StringComparer.OrdinalIgnoreCase);

    private readonly IWeighTransactionRepository _transactionRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IMaterialRepository _materialRepository;
    private readonly ISriLankaTimeZoneConverter _timeZoneConverter;

    public ErpTransactionPayloadBuilder(
        IWeighTransactionRepository transactionRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        ISriLankaTimeZoneConverter timeZoneConverter)
    {
        _transactionRepository = transactionRepository;
        _supplierRepository = supplierRepository;
        _materialRepository = materialRepository;
        _timeZoneConverter = timeZoneConverter;
    }

    public async Task<Result<ErpPostPreviewResultDto>> BuildAsync(
        ErpIntegrationProfile profile,
        long? transactionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var mapping = ErpJsonHelper.ParseStringMap(profile.TransactionRequestMappingJson);
        if (mapping.Count == 0)
            mapping = DefaultTransactionMapping();

        var values = transactionId.HasValue
            ? await BuildTransactionValuesAsync(transactionId.Value, profile.OutboundDateTimeFormat, cancellationToken)
            : BuildSampleValues(profile.OutboundDateTimeFormat);

        if (!values.IsSuccess || values.Value is null)
            return Result<ErpPostPreviewResultDto>.Failure(values.Error ?? "Payload values could not be built.");

        return BuildPayload(profile, mapping, values.Value);
    }

    public Result<ErpPostPreviewResultDto> BuildFromSnapshot(
        ErpIntegrationProfile profile,
        ErpCompletedTransactionSnapshotDto snapshot)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(snapshot);

        var mapping = ErpJsonHelper.ParseStringMap(profile.TransactionRequestMappingJson);
        if (mapping.Count == 0)
            mapping = DefaultTransactionMapping();

        return BuildPayload(profile, mapping, BuildSnapshotValues(snapshot, profile.OutboundDateTimeFormat));
    }

    // Single mapping resolver shared by preview, test POST, automatic outbox creation and regenerate.
    private static Result<ErpPostPreviewResultDto> BuildPayload(
        ErpIntegrationProfile profile,
        Dictionary<string, string> mapping,
        Dictionary<string, object?> values)
    {
        var mappingErrors = ErpTransactionMappingValidator.Validate(mapping, ErpOutboundFieldCatalog.FieldNames)
            .Where(x => x.Severity == ErpValidationSeverity.Error)
            .Select(x => x.Message)
            .ToArray();
        if (mappingErrors.Length > 0)
            return Result<ErpPostPreviewResultDto>.Failure(string.Join(" ", mappingErrors));

        var payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var issues = new List<ErpValidationIssueDto>();

        foreach (var (remoteProperty, truckMateField) in mapping)
        {
            if (!values.TryGetValue(truckMateField, out var value))
            {
                issues.Add(new ErpValidationIssueDto(
                    ErpValidationSeverity.Warning,
                    remoteProperty,
                    $"TruckMate field '{truckMateField}' is not recognized."));
                continue;
            }

            // The persisted final net is mandatory when mapped: never omit it and never substitute NetWeight.
            if (value is null && FinalNetFields.Contains(truckMateField))
            {
                return Result<ErpPostPreviewResultDto>.Failure(
                    $"The persisted final net weight is not available, so '{remoteProperty}' ({truckMateField}) cannot be generated. " +
                    "NetWeight is not used as a fallback.");
            }

            if (value is null && profile.OptionalFieldBehavior == OptionalFieldBehavior.Omit)
                continue;

            payload[remoteProperty] = value;
        }

        return Result<ErpPostPreviewResultDto>.Success(new ErpPostPreviewResultDto
        {
            JsonPayload = JsonSerializer.Serialize(payload, ErpJsonHelper.JsonOptions),
            Issues = issues
        });
    }

    private async Task<Result<Dictionary<string, object?>>> BuildTransactionValuesAsync(
        long transactionId,
        string dateFormat,
        CancellationToken cancellationToken)
    {
        var transaction = await _transactionRepository.GetByIdAsync(transactionId, cancellationToken);
        if (transaction is null)
            return Result<Dictionary<string, object?>>.Failure("Transaction was not found.");

        if (transaction.Status != TransactionStatus.Completed)
            return Result<Dictionary<string, object?>>.Failure("Only completed transactions can be used for ERP POST preview or testing.");

        var supplier = await _supplierRepository.GetByIdAsync(transaction.SupplierId, cancellationToken);
        if (supplier is null)
            return Result<Dictionary<string, object?>>.Failure("Transaction supplier was not found.");

        var material = await _materialRepository.GetByIdAsync(transaction.MaterialId, cancellationToken);
        if (material is null)
            return Result<Dictionary<string, object?>>.Failure("Transaction material was not found.");

        return Result<Dictionary<string, object?>>.Success(BuildValues(transaction, supplier, material, dateFormat));
    }

    private Dictionary<string, object?> BuildValues(
        WeighTransaction transaction,
        Supplier supplier,
        Material material,
        string dateFormat)
    {
        var secondWeightTimestamp = transaction.SecondWeightDateTimeUtc.HasValue
            ? FormatDate(transaction.SecondWeightDateTimeUtc.Value, dateFormat)
            : null;

        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SupplierCode"] = supplier.Code,
            ["SupplierName"] = transaction.SupplierNameSnapshot ?? supplier.Name,
            ["MaterialCode"] = material.Code,
            ["MaterialName"] = transaction.MaterialNameSnapshot ?? material.Name,
            ["VehicleNumber"] = transaction.VehicleNumber,
            ["FirstWeight"] = transaction.FirstWeight,
            ["FirstWeightTimestamp"] = FormatDate(transaction.FirstWeightDateTimeUtc, dateFormat),
            ["SecondWeight"] = transaction.SecondWeight,
            ["SecondWeightTimestamp"] = secondWeightTimestamp,
            ["NetWeight"] = transaction.NetWeight,
            ["PurchaseOrderNumber"] = transaction.PurchaseOrderNumber,
            ["TransactionNumber"] = transaction.TransactionNumber,
            ["BagCount"] = transaction.BagDetail?.BagCount ?? transaction.BagCount,
            ["BagUnitWeightGrams"] = transaction.BagDetail?.BagUnitWeightGrams,
            ["BagDeductionKilograms"] = transaction.BagDetail?.BagDeductionKilograms,
            ["ScaleNetWeight"] = transaction.BagDetail?.ScaleNetWeightKilograms ?? transaction.NetWeight,
            ["FinalNetWeight"] = transaction.BagDetail?.FinalNetWeightKilograms,
            ["FinalNetWeightKilograms"] = transaction.BagDetail?.FinalNetWeightKilograms,
            ["ScaleNetWeightKilograms"] = transaction.BagDetail?.ScaleNetWeightKilograms ?? transaction.NetWeight,
            ["TotalBagDeductionKilograms"] = transaction.BagDetail?.BagDeductionKilograms,
            ["NetAfterBagDeductionKilograms"] = transaction.BagDetail?.NetAfterBagDeductionKilograms,
            ["QualityDeductionMode"] = transaction.BagDetail?.QualityDeductionMode.ToString(),
            ["QualityDeductionPercentage"] = transaction.BagDetail?.QualityDeductionPercentage,
            ["QualityDeductionQuantityKilograms"] = transaction.BagDetail?.QualityDeductionQuantityKilograms,
            ["QualityDeductionKilograms"] = transaction.BagDetail?.QualityDeductionKilograms,
            ["BagLines"] = transaction.BagLines.Select(x => new ErpBagLineSnapshotDto(
                x.BagCodeSnapshot, x.BagNameSnapshot, x.Count,
                x.BagUnitWeightGrams, x.BagUnitWeightKilograms, x.DeductionKilograms)).ToArray()
        };
    }

    private Result<Dictionary<string, object?>> BuildSampleValues(string dateFormat)
    {
        var first = new DateTime(2026, 7, 22, 9, 30, 0, DateTimeKind.Unspecified);
        var second = new DateTime(2026, 7, 22, 10, 15, 0, DateTimeKind.Unspecified);

        return Result<Dictionary<string, object?>>.Success(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SupplierCode"] = "SUP002",
            ["SupplierName"] = "Demo Supplier Ltd",
            ["MaterialCode"] = "MAT001",
            ["MaterialName"] = "Ceylon Cinnamon Grade A",
            ["VehicleNumber"] = "WP CA-1234",
            ["FirstWeight"] = 14500.0m,
            ["FirstWeightTimestamp"] = first.ToString(dateFormat),
            ["SecondWeight"] = 4200.0m,
            ["SecondWeightTimestamp"] = second.ToString(dateFormat),
            ["NetWeight"] = 10300.0m,
            ["PurchaseOrderNumber"] = "PO00012",
            ["TransactionNumber"] = "26-000001",
            ["BagCount"] = 0,
            ["BagUnitWeightGrams"] = null,
            ["BagDeductionKilograms"] = 0m,
            ["ScaleNetWeight"] = 10300.0m,
            ["FinalNetWeight"] = 10300.0m,
            ["FinalNetWeightKilograms"] = 10300.0m,
            ["ScaleNetWeightKilograms"] = 10300.0m,
            ["TotalBagDeductionKilograms"] = 0m,
            ["NetAfterBagDeductionKilograms"] = 10300.0m,
            ["QualityDeductionMode"] = "None",
            ["QualityDeductionPercentage"] = null,
            ["QualityDeductionQuantityKilograms"] = null,
            ["QualityDeductionKilograms"] = 0m,
            ["BagLines"] = Array.Empty<ErpBagLineSnapshotDto>()
        });
    }

    private Dictionary<string, object?> BuildSnapshotValues(
        ErpCompletedTransactionSnapshotDto snapshot,
        string dateFormat)
    {
        var secondWeightTimestamp = snapshot.SecondWeightTimestampUtc.HasValue
            ? FormatDate(snapshot.SecondWeightTimestampUtc.Value, dateFormat)
            : null;

        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SupplierCode"] = snapshot.SupplierCode,
            ["SupplierName"] = snapshot.SupplierName,
            ["MaterialCode"] = snapshot.MaterialCode,
            ["MaterialName"] = snapshot.MaterialName,
            ["VehicleNumber"] = snapshot.VehicleNumber,
            ["FirstWeight"] = snapshot.FirstWeight,
            ["FirstWeightTimestamp"] = FormatDate(snapshot.FirstWeightTimestampUtc, dateFormat),
            ["SecondWeight"] = snapshot.SecondWeight,
            ["SecondWeightTimestamp"] = secondWeightTimestamp,
            ["NetWeight"] = snapshot.NetWeight,
            ["PurchaseOrderNumber"] = snapshot.PurchaseOrderNumber,
            ["TransactionNumber"] = snapshot.TransactionNumber,
            ["BagCount"] = snapshot.BagCount,
            ["BagUnitWeightGrams"] = snapshot.BagUnitWeightGrams,
            ["BagDeductionKilograms"] = snapshot.BagDeductionKilograms,
            ["ScaleNetWeight"] = snapshot.ScaleNetWeightKilograms,
            ["FinalNetWeight"] = snapshot.FinalNetWeightKilograms,
            ["FinalNetWeightKilograms"] = snapshot.FinalNetWeightKilograms,
            ["ScaleNetWeightKilograms"] = snapshot.ScaleNetWeightKilograms,
            ["TotalBagDeductionKilograms"] = snapshot.TotalBagDeductionKilograms,
            ["NetAfterBagDeductionKilograms"] = snapshot.NetAfterBagDeductionKilograms,
            ["QualityDeductionMode"] = snapshot.QualityDeductionMode,
            ["QualityDeductionPercentage"] = snapshot.QualityDeductionPercentage,
            ["QualityDeductionQuantityKilograms"] = snapshot.QualityDeductionQuantityKilograms,
            ["QualityDeductionKilograms"] = snapshot.QualityDeductionKilograms,
            ["BagLines"] = snapshot.BagLines
        };
    }

    private string FormatDate(DateTime dateTime, string format)
    {
        return _timeZoneConverter.ToSriLankaTime(dateTime).ToString(format);
    }

    public static Dictionary<string, string> DefaultTransactionMapping()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["supplier_code"] = "SupplierCode",
            ["supplier_name"] = "SupplierName",
            ["material_code"] = "MaterialCode",
            ["material_name"] = "MaterialName",
            ["vehicle_number"] = "VehicleNumber",
            ["first_weight"] = "FirstWeight",
            ["first_weight_timestamp"] = "FirstWeightTimestamp",
            ["second_weight"] = "SecondWeight",
            ["second_weight_timestamp"] = "SecondWeightTimestamp",
            ["net_weight"] = "FinalNetWeightKilograms",
            ["po_number"] = "PurchaseOrderNumber"
        };
    }
}
