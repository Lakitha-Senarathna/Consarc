using TruckMate.Domain.Common;

namespace TruckMate.Domain.Entities;

public sealed class PrinterSetting : AuditableEntity<int>
{
    public int SingletonKey { get; private set; } = 1;
    public string PrinterName { get; private set; } = string.Empty;

    private PrinterSetting()
    {
    }

    public PrinterSetting(string printerName)
    {
        Update(printerName);
    }

    public void Update(string printerName)
    {
        PrinterName = string.IsNullOrWhiteSpace(printerName) ? string.Empty : printerName.Trim();
    }
}
