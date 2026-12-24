using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Files;

public interface IFilePathProvider
{
    string BuildPdfPath(string transactionNumber, PdfVersionType versionType, DateTime utcNow);
}