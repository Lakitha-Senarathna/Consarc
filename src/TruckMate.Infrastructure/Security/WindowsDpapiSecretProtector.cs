using System.Security.Cryptography;
using System.Text;
using TruckMate.Application.Abstractions.Security;

namespace TruckMate.Infrastructure.Security;

public sealed class WindowsDpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TruckMate.ErpIntegration.ApiKey.v1");

    public string Protect(string plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText))
            throw new ArgumentException("Secret value is required.", nameof(plainText));

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI secret protection is supported only on Windows.");

        var bytes = Encoding.UTF8.GetBytes(plainText);
        var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.LocalMachine);
        return Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
            throw new ArgumentException("Protected secret value is required.", nameof(protectedText));

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI secret protection is supported only on Windows.");

        var bytes = Convert.FromBase64String(protectedText);
        var plainBytes = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.LocalMachine);
        return Encoding.UTF8.GetString(plainBytes);
    }
}
