using RuntimePaths = TruckMate.Infrastructure.System.TruckMateRuntimePaths;

namespace TruckMate.Infrastructure.Files;

public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    public string BasePath { get; set; } = RuntimePaths.PdfDirectory;
}
