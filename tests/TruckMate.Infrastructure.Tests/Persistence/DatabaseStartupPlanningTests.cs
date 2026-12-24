using FluentAssertions;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Persistence.Startup;

namespace TruckMate.Infrastructure.Tests.Persistence;

public sealed class DatabaseStartupPlanningTests
{
    // ----------------------------------------------------------------- planner

    [Fact]
    public void Plan_FreshDatabase_UsesMigrationsToCreateIt_AndNeverBacksUp()
    {
        var plan = DatabaseStartupPlanner.Plan(databaseExists: false, pendingMigrationCount: 12);

        plan.Action.Should().Be(DatabaseStartupAction.CreateDatabaseWithMigrations);
        plan.ApplyMigrations.Should().BeTrue();
        plan.RequiresBackup.Should().BeFalse("there is nothing to back up before the database exists");
    }

    [Fact]
    public void Plan_ExistingDatabaseWithPendingMigrations_BacksUpBeforeMigrating()
    {
        var plan = DatabaseStartupPlanner.Plan(databaseExists: true, pendingMigrationCount: 1);

        plan.Action.Should().Be(DatabaseStartupAction.BackupThenMigrate);
        plan.RequiresBackup.Should().BeTrue();
        plan.ApplyMigrations.Should().BeTrue();
    }

    [Fact]
    public void Plan_ExistingDatabaseAtLatestMigration_StartsNormally()
    {
        var plan = DatabaseStartupPlanner.Plan(databaseExists: true, pendingMigrationCount: 0);

        plan.Action.Should().Be(DatabaseStartupAction.NoMigrationNeeded);
        plan.RequiresBackup.Should().BeFalse();
        plan.ApplyMigrations.Should().BeFalse();
    }

    // ----------------------------------------------------------------- failure classification

    [Theory]
    [InlineData(262)]
    [InlineData(229)]
    [InlineData(15247)]
    public void Classify_CreateDatabasePermissionDenied_IsNotReportedAsAConnectionFailure(int sqlError)
    {
        var kind = DatabaseStartupFailureClassifier.Classify(
            DatabaseStartupStage.Migrate, databaseExists: false, new[] { sqlError }, sawSqlException: true);

        kind.Should().Be(DatabaseStartupFailureKind.CreateDatabasePermissionDenied);
        DatabaseStartupMessages.For(kind, @".\SQLEXPRESS", "TruckMate_ECOSpices")
            .Should().Contain("does not have permission to create the TruckMate_ECOSpices database")
            .And.NotContain("connect to");
    }

    [Theory]
    [InlineData(53)]
    [InlineData(-1)]
    [InlineData(26)]
    [InlineData(10061)]
    public void Classify_ServerNotReachable_AsksForSqlServerExpress(int sqlError)
    {
        var kind = DatabaseStartupFailureClassifier.Classify(
            DatabaseStartupStage.Probe, databaseExists: null, new[] { sqlError }, sawSqlException: true);

        kind.Should().Be(DatabaseStartupFailureKind.ServerUnavailable);
        DatabaseStartupMessages.For(kind, @".\SQLEXPRESS", "TruckMate_ECOSpices")
            .Should().StartWith("Microsoft SQL Server Express is required.");
    }

    [Fact]
    public void Classify_WindowsLoginRefused_IsALoginProblemNotAMissingServer()
    {
        var kind = DatabaseStartupFailureClassifier.Classify(
            DatabaseStartupStage.Probe, databaseExists: null, new[] { 18456 }, sawSqlException: true);

        kind.Should().Be(DatabaseStartupFailureKind.LoginFailed);
    }

    [Fact]
    public void Classify_UnrecognisedSqlErrorWhileCreatingNewDatabase_IsACreateFailure()
    {
        DatabaseStartupFailureClassifier.Classify(
                DatabaseStartupStage.Migrate, databaseExists: false, new[] { 1802 }, sawSqlException: true)
            .Should().Be(DatabaseStartupFailureKind.CreateDatabaseFailed);
    }

    [Fact]
    public void Classify_PermissionNumberOnAnExistingDatabase_IsAMigrationFailureNotACreatePermissionMessage()
    {
        DatabaseStartupFailureClassifier.Classify(
                DatabaseStartupStage.Migrate, databaseExists: true, new[] { 229 }, sawSqlException: true)
            .Should().Be(DatabaseStartupFailureKind.MigrationFailed);
    }

    [Theory]
    [InlineData(DatabaseStartupStage.Backup, DatabaseStartupFailureKind.BackupFailed)]
    [InlineData(DatabaseStartupStage.Seed, DatabaseStartupFailureKind.SeedFailed)]
    [InlineData(DatabaseStartupStage.Validate, DatabaseStartupFailureKind.ReadinessFailed)]
    public void Classify_LaterStages_ReportThatStage(DatabaseStartupStage stage, DatabaseStartupFailureKind expected)
    {
        DatabaseStartupFailureClassifier.Classify(stage, databaseExists: true, new[] { 53 }, sawSqlException: true)
            .Should().Be(expected);
    }

    // ----------------------------------------------------------------- readiness

    [Fact]
    public void Readiness_FullySeededDatabase_HasNoProblems()
    {
        StartupReadinessEvaluator.Evaluate(ReadySnapshot()).Should().BeEmpty();
    }

    [Fact]
    public void Readiness_ReportsExactlyWhatIsMissing()
    {
        var snapshot = ReadySnapshot() with
        {
            RoleNames = new[] { "SuperAdmin", "Admin" },
            ActiveDirectionOptionCount = 0,
            FeatureToggles = Array.Empty<FeatureToggleType>(),
            HasCompanyProfile = false,
            HasIndicatorSettings = false,
            HasPrinterSettings = false,
            PendingMigrationCount = 2
        };

        var problems = StartupReadinessEvaluator.Evaluate(snapshot);

        problems.Should().Contain(x => x.Contains("not at the latest migration"));
        problems.Should().Contain(x => x.Contains("Auditor") && x.Contains("Operator"));
        problems.Should().Contain(x => x.Contains("Type"));
        problems.Should().Contain(x => x.Contains("Feature toggles"));
        problems.Should().Contain(x => x.Contains("company profile"));
        problems.Should().Contain(x => x.Contains("indicator settings"));
        problems.Should().Contain(x => x.Contains("printer settings"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain-text-password")]
    [InlineData("$2b$12$tooShort")]
    public void Readiness_SuperAdminHashThatIsNotBcrypt_IsReported(string? hash)
    {
        var problems = StartupReadinessEvaluator.Evaluate(ReadySnapshot() with { SuperAdminPasswordHash = hash });

        problems.Should().ContainSingle(x => x.Contains("Super Admin password hash"));
    }

    [Fact]
    public void Readiness_MissingSuperAdminUsername_IsReported()
    {
        var problems = StartupReadinessEvaluator.Evaluate(ReadySnapshot() with { SuperAdminUsername = " " });

        problems.Should().ContainSingle(x => x.Contains("Super Admin username"));
    }

    private static StartupDataSnapshot ReadySnapshot() => new(
        RoleNames: new[] { "SuperAdmin", "Admin", "Auditor", "Operator" },
        ActiveDirectionOptionCount: 4,
        FeatureToggles: Enum.GetValues<FeatureToggleType>(),
        HasCompanyProfile: true,
        HasIndicatorSettings: true,
        HasPrinterSettings: true,
        PendingMigrationCount: 0,
        SuperAdminUsername: "MASTERADMIN",
        SuperAdminPasswordHash: "$2b$12$fpJpQ1NcUmQo1v3PedJ/z.YZ1XFPtjZPYEMWKKmYdHlE7BLQHWuju");
}
