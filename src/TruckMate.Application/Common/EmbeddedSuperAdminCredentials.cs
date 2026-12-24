using BCrypt.Net;

namespace TruckMate.Application.Common;

public static class EmbeddedSuperAdminCredentials
{
    // Store username as BCrypt hash also.
    // Do NOT store plain username.
    private const string UsernameHash = "$2b$12$aPY3f8I4Vl7nepgy3aQMCuWyLty7/Z5f3DtzJ1gSivgOgPSTWS41y";

    // Store password hash.
    // You said you will provide this hash.
    private const string PasswordHash = "$2b$12$fpJpQ1NcUmQo1v3PedJ/z.YZ1XFPtjZPYEMWKKmYdHlE7BLQHWuju";

    public static bool Validate(string? username, string? password)
    {
        if (string.IsNullOrWhiteSpace(username))
            return false;

        if (string.IsNullOrWhiteSpace(password))
            return false;

        var normalizedUsername = username.Trim().ToLowerInvariant();

        var isUsernameValid = BCrypt.Net.BCrypt.Verify(
            normalizedUsername,
            UsernameHash);

        if (!isUsernameValid)
            return false;

        return BCrypt.Net.BCrypt.Verify(password, PasswordHash);
    }
}