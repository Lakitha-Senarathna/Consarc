using TruckMate.Application.DTOs.Reports;

namespace TruckMate.Application.Abstractions.Pdf;

public interface IPdfGenerator
{
    Task<byte[]> GenerateFirstWeightPdfAsync(FirstWeightPdfModel model, CancellationToken cancellationToken = default);
    Task<byte[]> GenerateFinalWeightPdfAsync(FinalWeightPdfModel model, CancellationToken cancellationToken = default);
    Task<byte[]> GenerateTransactionReportPdfAsync(
    TransactionReportPdfModel model,
    CancellationToken cancellationToken = default);
}