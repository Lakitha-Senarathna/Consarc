using System.Security.Cryptography;
using System.Text;
using TruckMate.Application.Abstractions.Security;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>
/// Windows DPAPI protection for the ANPR camera credentials, bound to this computer (<see cref="DataProtectionScope.LocalMachine"/>),
/// not to one Windows profile: every Windows account that operates TruckMate on this workstation can read the settings, and a
/// copy of the file on another computer is useless. It has its own entropy, so a value protected for another TruckMate secret
/// (for example the ERP API key) can never be decrypted here and vice versa.
/// </summary>
public sealed class AnprDpapiSecretProtector : ISecretProtector
{
    // Customer specific on purpose: the same blob cannot be replayed into another customer's TruckMate install.
    // Derived from the same customer folder name as the data path, so the two can never drift apart.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes(
        TruckMate.Infrastructure.System.TruckMateRuntimePaths.CustomerDataFolderName + "|ANPR.CameraCredentials|v1");

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            throw new ArgumentException("A value to protect is required.", nameof(plainText));

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI protection is supported only on Windows.");

        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plainText), Entropy, DataProtectionScope.LocalMachine);
        return Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
            throw new ArgumentException("A protected value is required.", nameof(protectedText));

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI protection is supported only on Windows.");

        var plainBytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedText), Entropy, DataProtectionScope.LocalMachine);
        return Encoding.UTF8.GetString(plainBytes);
    }
}
