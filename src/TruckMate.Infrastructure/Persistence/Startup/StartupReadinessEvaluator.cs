using System.Text.RegularExpressions;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Startup;

public sealed record StartupDataSnapshot(
    IReadOnlyCollection<string> RoleNames,
    int ActiveDirectionOptionCount,
    IReadOnlyCollection<FeatureToggleType> FeatureToggles,
    bool HasCompanyProfile,
    bool HasIndicatorSettings,
    bool HasPrinterSettings,
    int PendingMigrationCount,
    string? SuperAdminUsername,
    string? SuperAdminPasswordHash);

/// <summary>
/// Read-only check that a freshly migrated and seeded database (or an upgraded one) has everything TruckMate needs to
/// reach the login screen. It only reports; it never repairs or deletes anything.
/// </summary>
public static class StartupReadinessEvaluator
{
    public static readonly IReadOnlyList<string> RequiredRoles = new[] { "SuperAdmin", "Admin", "Auditor", "Operator" };

    private static readonly Regex BcryptHashPattern = new(@"^\$2[abxy]\$\d{2}\$[./A-Za-z0-9]{53}$", RegexOptions.Compiled);

    public static IReadOnlyList<string> Evaluate(StartupDataSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var problems = new List<string>();

        if (snapshot.PendingMigrationCount > 0)
            problems.Add($"The database schema is not at the latest migration ({snapshot.PendingMigrationCount} migration(s) still pending).");

        var missingRoles = RequiredRoles
            .Where(required => !snapshot.RoleNames.Contains(required, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        if (missingRoles.Length > 0)
            problems.Add($"Required roles are missing: {string.Join(", ", missingRoles)}.");

        if (snapshot.ActiveDirectionOptionCount <= 0)
            problems.Add("No active transaction Type (direction option) exists.");

        var missingToggles = Enum.GetValues<FeatureToggleType>()
            .Where(feature => !snapshot.FeatureToggles.Contains(feature))
            .ToArray();
        if (missingToggles.Length > 0)
            problems.Add($"Feature toggles are missing: {string.Join(", ", missingToggles)}.");

        if (!snapshot.HasCompanyProfile)
            problems.Add("The company profile record is missing.");
        if (!snapshot.HasIndicatorSettings)
            problems.Add("The indicator settings record is missing.");
        if (!snapshot.HasPrinterSettings)
            problems.Add("The printer settings record is missing.");

        if (string.IsNullOrWhiteSpace(snapshot.SuperAdminUsername))
            problems.Add("The Super Admin username is not configured (appsettings.json SuperAdmin:Username).");
        if (!IsWellFormedBcryptHash(snapshot.SuperAdminPasswordHash))
            problems.Add("The Super Admin password hash is missing or is not a valid BCrypt hash (appsettings.json SuperAdmin:PasswordHash).");

        return problems;
    }

    public static bool IsWellFormedBcryptHash(string? hash) =>
        !string.IsNullOrWhiteSpace(hash) && BcryptHashPattern.IsMatch(hash);
}
