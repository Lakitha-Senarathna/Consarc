using System.Text;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.DTOs.Reports;

namespace TruckMate.Infrastructure.Pdf;

public sealed class StubPdfGenerator : IPdfGenerator
{
    public Task<byte[]> GenerateFirstWeightPdfAsync(FirstWeightPdfModel model, CancellationToken cancellationToken = default)
    {
        var content = $"""
        TruckMate - First Weight Slip
        Company: {model.CompanyProfile.Name}
        Transaction: {model.Transaction.TransactionNumber}
        Vehicle: {model.Transaction.VehicleNumber}
        First Weight: {model.Transaction.FirstWeight}
        """;

        return Task.FromResult(Encoding.UTF8.GetBytes(content));
    }

    public Task<byte[]> GenerateFinalWeightPdfAsync(FinalWeightPdfModel model, CancellationToken cancellationToken = default)
    {
        var content = $"""
        TruckMate - Final Ticket
        Company: {model.CompanyProfile.Name}
        Transaction: {model.Transaction.TransactionNumber}
        Vehicle: {model.Transaction.VehicleNumber}
        First Weight: {model.Transaction.FirstWeight}
        Second Weight: {model.Transaction.SecondWeight}
        Scale Net Weight: {model.Transaction.ScaleNetWeightDisplay}
        Bag Count: {model.Transaction.BagCount}
        Bag Deduction: {model.Transaction.BagDeductionDisplay}
        Final Net Weight: {model.Transaction.FinalNetWeightDisplay}
        """;

        return Task.FromResult(Encoding.UTF8.GetBytes(content));
    }

    public Task<byte[]> GenerateTransactionReportPdfAsync(
    TransactionReportPdfModel model,
    CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();

        sb.AppendLine("TruckMate - Transaction Report");
        sb.AppendLine($"Generated: {model.GeneratedOnLocal}");
        sb.AppendLine("-----------------------------------");

        foreach (var item in model.Items)
        {
            sb.AppendLine(
                $"{item.TransactionNumber} | {item.VehicleNumber} | {item.Status} | PO: {item.PurchaseOrderNumber} | Bags: {item.BagCount} | Scale: {item.ScaleNetWeightDisplay} | Deduction: {item.BagDeductionDisplay} | Final: {item.FinalNetWeightDisplay}");
        }

        sb.AppendLine("-----------------------------------");
        sb.AppendLine($"Total Records: {model.TotalRecords}");
        sb.AppendLine($"Total Scale Net Weight: {model.TotalScaleNetWeight}");
        sb.AppendLine($"Total Bag Deduction: {model.TotalBagDeduction}");
        sb.AppendLine($"Total Final Net Weight: {model.TotalFinalNetWeight}");

        return Task.FromResult(Encoding.UTF8.GetBytes(sb.ToString()));
    }
}
