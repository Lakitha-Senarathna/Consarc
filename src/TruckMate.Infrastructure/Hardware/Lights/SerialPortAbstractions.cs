using System.IO.Ports;

namespace TruckMate.Infrastructure.Hardware.Lights;

public interface ISerialPortAdapter : IDisposable
{
    string PortName { get; }
    bool IsOpen { get; }
    void Open();
    void Close();
    void DiscardInBuffer();
    void DiscardOutBuffer();
    void WriteLine(string text);
}

public interface ISerialPortEnumerator
{
    IReadOnlyList<string> GetPorts();
}

public sealed class SystemSerialPortAdapter : ISerialPortAdapter
{
    private readonly SerialPort _port;

    public SystemSerialPortAdapter(string portName, int baudRate)
    {
        _port = new SerialPort(portName, baudRate)
        {
            NewLine = "\n",
            DtrEnable = false, // Prevents ESP32 auto-reset when opening the serial port.
            RtsEnable = false,
            WriteTimeout = 1000,
            ReadTimeout = 1000
        };
    }

    public string PortName => _port.PortName;
    public bool IsOpen => _port.IsOpen;
    public void Open() => _port.Open();
    public void Close() => _port.Close();
    public void DiscardInBuffer() => _port.DiscardInBuffer();
    public void DiscardOutBuffer() => _port.DiscardOutBuffer();
    public void WriteLine(string text) => _port.WriteLine(text);
    public void Dispose() => _port.Dispose();
}

public sealed class SystemSerialPortEnumerator : ISerialPortEnumerator
{
    public IReadOnlyList<string> GetPorts()
    {
        var ports = new HashSet<string>(SerialPort.GetPortNames(), StringComparer.Ordinal);

        // On Linux, SerialPort.GetPortNames() can miss USB-to-UART adapters (CP2102, CH340, etc.).
        if (OperatingSystem.IsLinux() && Directory.Exists("/dev"))
        {
            foreach (var pattern in new[] { "ttyUSB*", "ttyACM*" })
            {
                foreach (var device in Directory.EnumerateFiles("/dev", pattern))
                {
                    ports.Add(device);
                }
            }
        }

        return ports
            .OrderBy(GetPortPriority)
            .ThenBy(p => p, StringComparer.Ordinal)
            .ToArray();
    }

    private static int GetPortPriority(string portName)
    {
        if (portName.Contains("ttyUSB", StringComparison.OrdinalIgnoreCase) ||
            portName.Contains("ttyACM", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 2;
    }
}
