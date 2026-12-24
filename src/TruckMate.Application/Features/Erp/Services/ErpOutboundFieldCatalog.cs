using TruckMate.Application.DTOs.Erp;

namespace TruckMate.Application.Features.Erp.Services;

public sealed class ErpOutboundFieldCatalog
{
    private static readonly IReadOnlyList<ErpOutboundFieldDefinitionDto> Fields =
    [
        new("SupplierCode", "Supplier Code", true),
        new("SupplierName", "Supplier Name", true),
        new("MaterialCode", "Material Code", true),
        new("MaterialName", "Material Name", true),
        new("VehicleNumber", "Vehicle Number", true),
        new("FirstWeight", "First Weight", true),
        new("FirstWeightTimestamp", "First Weight Timestamp", true),
        new("SecondWeight", "Second Weight", true),
        new("SecondWeightTimestamp", "Second Weight Timestamp", true),
        new("NetWeight", "Net Weight", true),
        new("PurchaseOrderNumber", "PO Number", false),
        new("TransactionNumber", "Ticket Number", false),
        new("BagCount", "Bag Count", false),
        new("BagUnitWeightGrams", "Bag Unit Weight Grams", false),
        new("BagDeductionKilograms", "Bag Deduction Kilograms", false),
        new("ScaleNetWeight", "Scale Net Weight", false),
        new("FinalNetWeight", "Final Net Weight", false),
        new("FinalNetWeightKilograms", "Final Net Weight Kilograms", false),
        new("ScaleNetWeightKilograms", "Scale Net Weight Kilograms", false),
        new("TotalBagDeductionKilograms", "Total Bag Deduction Kilograms", false),
        new("NetAfterBagDeductionKilograms", "Net After Bag Deduction Kilograms", false),
        new("QualityDeductionMode", "Quality Deduction Mode", false),
        new("QualityDeductionPercentage", "Quality Deduction Percentage", false),
        new("QualityDeductionQuantityKilograms", "Quality Deduction Quantity Kilograms", false),
        new("QualityDeductionKilograms", "Quality Deduction Kilograms", false),
        new("BagLines", "Bag Lines", false)
    ];

    private static readonly IReadOnlyList<string> FieldNameList = Fields.Select(x => x.FieldName).ToArray();

    /// <summary>Names of every TruckMate field the payload builder can supply.</summary>
    public static IReadOnlyList<string> FieldNames => FieldNameList;

    public IReadOnlyList<ErpOutboundFieldDefinitionDto> GetFields() => Fields;
}
