using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class PdfLog : AuditableEntity<long>
{
    public long WeighTransactionId { get; private set; }
    public string FilePath { get; private set; } = string.Empty;
    public PdfVersionType VersionType { get; private set; }

    private PdfLog() { }

    public PdfLog(string filePath, PdfVersionType versionType, DateTime? createdAt = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("PDF file path is required.", nameof(filePath));

        FilePath = filePath.Trim();
        VersionType = versionType;
        SetCreated(createdAt: createdAt);
    }
}
