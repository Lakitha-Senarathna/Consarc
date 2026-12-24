using Microsoft.Extensions.Options;
using TruckMate.Application.Abstractions.Files;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Files;

public sealed class WeighbridgeFilePathProvider : IFilePathProvider
{
    private readonly FileStorageOptions _options;

    public WeighbridgeFilePathProvider(IOptions<FileStorageOptions> options)
    {
        _options = options.Value;
    }

    public string BuildPdfPath(string transactionNumber, PdfVersionType versionType, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(transactionNumber))
            throw new ArgumentException("Transaction number is required.", nameof(transactionNumber));

        var year = utcNow.Year.ToString();
        var month = utcNow.Month.ToString("00");

        var fileName = versionType switch
        {
            PdfVersionType.FirstWeightSlip => $"{transactionNumber}_1st.pdf",
            PdfVersionType.FinalTicket => $"{transactionNumber}_Final.pdf",
            _ => $"{transactionNumber}.pdf"
        };

        return Path.Combine(_options.BasePath, year, month, fileName);
    }
}