namespace TruckMate.Application.Abstractions.Printing;

public interface IPrinterDiscoveryService
{
    IReadOnlyList<string> GetInstalledPrinters();
    string? GetDefaultPrinterName();
}
