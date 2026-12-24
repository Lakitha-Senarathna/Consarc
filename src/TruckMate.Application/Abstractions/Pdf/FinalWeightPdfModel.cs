using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.DTOs.Transactions;

namespace TruckMate.Application.Abstractions.Pdf;

public sealed class FinalWeightPdfModel
{
    public CompanyProfileDto CompanyProfile { get; init; } = new();
    public WeighTransactionDto Transaction { get; init; } = new();
    public IReadOnlyCollection<string> SnapshotPaths { get; init; } = Array.Empty<string>();
}