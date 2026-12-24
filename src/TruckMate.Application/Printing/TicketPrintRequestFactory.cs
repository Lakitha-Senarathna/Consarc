using System.Globalization;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Printing;

/// <summary>
/// Lookup and company values that are not part of the persisted transaction.
/// </summary>
public sealed record TicketPrintContext(
    string CompanyName,
    string CompanyAddress,
    string? CompanyContact,
    string? PreferredPrinterName,
    string Supplier,
    string Material,
    string Transporter,
    string OperatorName,
    string CopyTag);

/// <summary>
/// Single place that turns a persisted transaction (including its BagDetail and BagLines snapshots)
/// into a ticket request, so the live print worker and any other print path cannot diverge.
/// Only snapshot values from the DTO are used; the Bag master is never consulted.
/// </summary>
public static class TicketPrintRequestFactory
{
    // Formatted with the invariant culture because TicketPrintDocumentBuilder parses these strings
    // (invariant first) before re-formatting them for the page.
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static TicketPrintRequest Create(
        WeighTransactionDto dto,
        TicketPrintLayout layout,
        TicketPrintContext context)
    {
        ArgumentNullException.ThrowIfNull(dto);
        ArgumentNullException.ThrowIfNull(context);

        var firstRemark = dto.Remarks
            .OrderBy(x => x.CreatedAtUtc)
            .FirstOrDefault(x => x.IsInitial)?.Text ?? string.Empty;

        var secondRemark = dto.Remarks
            .OrderByDescending(x => x.CreatedAtUtc)
            .FirstOrDefault(x => !x.IsInitial)?.Text ?? string.Empty;

        var isCompleted = dto.SecondWeight.HasValue;
        var hasQualityDeduction = isCompleted &&
            (dto.QualityDeductionMode != QualityDeductionMode.None || dto.QualityDeductionKg > 0m);
        var hasAnyDeduction = hasQualityDeduction || dto.BagDeductionDisplay > 0m;

        return new TicketPrintRequest
        {
            Layout = layout,
            DocumentName = dto.TransactionNumber,
            PreferredPrinterName = context.PreferredPrinterName,

            CompanyName = context.CompanyName,
            CompanyAddress = context.CompanyAddress,
            CompanyContact = context.CompanyContact,

            TransactionNumber = dto.TransactionNumber,

            DirectionText = dto.DirectionType.ToDisplayText(),
            DirectionSubType = dto.DirectionOptionName ?? string.Empty,

            Supplier = context.Supplier,
            VehicleNumber = dto.VehicleNumber,
            Material = context.Material,
            Transporter = context.Transporter,
            Driver = dto.DriverName ?? string.Empty,

            OperatorName = context.OperatorName,

            DateTimeInText = dto.FirstWeightDateTimeUtc.ToString("dd/MM/yyyy HH:mm", Culture),
            DateTimeOutText = dto.SecondWeightDateTimeUtc?.ToString("dd/MM/yyyy HH:mm", Culture) ?? string.Empty,

            FirstWeightText = dto.FirstWeight.ToString("N0", Culture),
            SecondWeightText = dto.SecondWeight?.ToString("N0", Culture) ?? string.Empty,
            NetWeightText = dto.NetWeight?.ToString("N0", Culture) ?? string.Empty,
            PurchaseOrderNumber = dto.PurchaseOrderNumber ?? string.Empty,

            BagCountText = dto.BagCount?.ToString("N0", Culture) ?? string.Empty,
            BagSummaryText = string.Join(", ", dto.BagLines.Select(x => $"{x.BagName} x{x.Count.ToString(Culture)}")),
            ScaleNetWeightText = dto.ScaleNetWeightDisplay.ToString("N0", Culture),
            BagDeductionText = dto.BagDeductionDisplay.ToString("N3", Culture),
            QualityDeductionText = hasQualityDeduction ? dto.QualityDeductionKg.ToString("N3", Culture) : string.Empty,
            NetAfterBagsText = isCompleted && hasAnyDeduction && dto.NetAfterBagDeductionKg.HasValue
                ? dto.NetAfterBagDeductionKg.Value.ToString("N3", Culture)
                : string.Empty,
            FinalNetWeightText = dto.FinalNetWeightDisplay.ToString("N3", Culture),
            BagUnitWeightText = dto.BagUnitWeightGrams.HasValue
                ? $"{dto.BagUnitWeightGrams.Value.ToString("N3", Culture)} g"
                : string.Empty,

            FirstWeightRemark = firstRemark,
            SecondWeightRemark = secondRemark,
            Remark = string.Join(", ", dto.Remarks.Select(r => r.Text)),

            CopyTag = context.CopyTag
        };
    }
}
