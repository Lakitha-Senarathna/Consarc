using Microsoft.Win32;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using TruckMate.Application.Abstractions.System;

[SupportedOSPlatform("windows")]
public sealed class MachineIdentifierProvider : IMachineIdentifierProvider
{
    public Task<string> GetMachineUuidAsync()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        var raw = key?.GetValue("MachineGuid")?.ToString();

        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("Machine UUID not found.");

        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));

        return Task.FromResult(Convert.ToHexString(hash));
    }
}
