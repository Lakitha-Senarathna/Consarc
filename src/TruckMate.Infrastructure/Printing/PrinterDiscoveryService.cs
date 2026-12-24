using System.Drawing.Printing;
using System.Runtime.Versioning;
using TruckMate.Application.Abstractions.Printing;

namespace TruckMate.Infrastructure.Printing;

[SupportedOSPlatform("windows")]
public sealed class PrinterDiscoveryService : IPrinterDiscoveryService
{
    public IReadOnlyList<string> GetInstalledPrinters()
    {
        return PrinterSettings.InstalledPrinters
            .Cast<string>()
            .OrderBy(x => x)
            .ToList();
    }

    public string? GetDefaultPrinterName()
    {
        var printerName = new PrinterSettings().PrinterName;
        return string.IsNullOrWhiteSpace(printerName)
            ? null
            : printerName.Trim();
    }
}
