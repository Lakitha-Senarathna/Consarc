using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using TruckMate.Infrastructure.Persistence.Startup;

namespace TruckMate.Infrastructure.Tests.Release;

/// <summary>
/// Static checks over the files that make up the Consarc release. They read source files only (no database, no installer
/// compiler) and fail if the package ever drifts back to another customer's identity, database, folder, mutex or installer id.
/// </summary>
public sealed class ConsarcReleaseConfigurationTests
{
    private const string ConsarcDatabase = "TruckMate_ConsarcDB";
    private const string ConsarcInstaller = "TruckMate-Consarc-Setup.iss";

    private static readonly Regex AppIdPattern = new(@"AppId=\{\{([^}]+)\}", RegexOptions.Compiled);
    private static readonly Regex SqlExpressOrAttachPattern = new(@"SQLEXPRESS|AttachDbFilename", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OtherCustomerPattern = new(@"ECOSpices|Eco Spices|EcoSolution|Eco Solution|DIMO|Newro|PGP|Swissteck", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // The AppId the Eco Spices installer (kept in this tree for reference) was published with.
    private const string EcoSpicesAppId = "3C9E4A71-8F2B-4D65-A1C7-5E0B92D6F834";

    [Fact]
    public void AppSettings_TargetsTheConsarcDatabaseOnLocalDb_WithoutSqlExpressAttachOrAnotherCustomer()
    {
        var text = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "appsettings.json");

        text.Should().Contain("(localdb)\\\\MSSQLLocalDB");
        text.Should().Contain("Database=" + ConsarcDatabase + ";");
        SqlExpressOrAttachPattern.IsMatch(text).Should().BeFalse("Consarc uses LocalDB, and the application (not the connection string) creates the MDF");
        text.Should().Contain("TruckMate_Consarc\\\\PDF");
        OtherCustomerPattern.IsMatch(text).Should().BeFalse("no other customer's database, folder or name may remain in appsettings.json");
    }

    [Fact]
    public void Installer_HasItsOwnPermanentAppId_NoneOfTheOtherScriptsUse()
    {
        var script = ReadRepoFile("Installer", ConsarcInstaller);
        var match = AppIdPattern.Match(script);
        match.Success.Should().BeTrue("the Consarc installer must declare an AppId");
        var consarcAppId = match.Groups[1].Value;

        consarcAppId.Should().NotBeEquivalentTo(EcoSpicesAppId, "the Consarc installer must never upgrade or replace an Eco Spices installation");
        Guid.TryParse(consarcAppId, out _).Should().BeTrue();

        var otherIds = Directory.GetFiles(Path.Combine(RepoRoot(), "Installer"), "*.iss")
            .Where(x => !string.Equals(Path.GetFileName(x), ConsarcInstaller, StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => AppIdPattern.Matches(File.ReadAllText(x)).Select(m => m.Groups[1].Value))
            .ToList();

        otherIds.Should().NotBeEmpty("the other customers' scripts are the comparison set");
        otherIds.Should().NotContain(id => string.Equals(id, consarcAppId, StringComparison.OrdinalIgnoreCase),
            "reusing another product's AppId would make this installer upgrade/replace that install");
    }

    [Fact]
    public void Installer_UsesTheConsarcIdentityAndNoLocalDbOrOtherCustomer()
    {
        var script = ReadRepoFile("Installer", ConsarcInstaller);

        script.Should().Contain("AppMutex=Global\\TruckMate_Consarc_SingleInstance");
        script.Should().Contain("SetupMutex=TruckMate_Consarc_Setup");
        script.Should().Contain("DefaultDirName={autopf}\\TruckMate Consarc");
        script.Should().Contain("#define MyDataFolder \"TruckMate_Consarc\"");
        script.Should().Contain("#define MyAppVersion \"1.0.2\"");
        script.Should().Contain("OutputBaseFilename=TruckMate_Consarc_UAT_Setup_v{#MyAppVersion}",
            "the UAT build must not be confusable with the earlier v1.0.1 / SQL Express installers");
        script.Should().Contain(ConsarcDatabase);
        OtherCustomerPattern.IsMatch(script).Should().BeFalse("the Consarc installer must not mention another customer");
        SqlExpressOrAttachPattern.IsMatch(script).Should().BeFalse("the installer has no SQL Express service logic any more");
        script.Should().Contain("onlyifdoesntexist", "an upgrade must not overwrite the customer's appsettings.json");
    }

    [Fact]
    public void TheInstallerMutex_IsTheOneTheApplicationTakes_AndDiffersFromEveryOtherCustomers()
    {
        var app = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "App.xaml.cs");
        var script = ReadRepoFile("Installer", ConsarcInstaller);

        app.Should().Contain("Global\\TruckMate_Consarc_SingleInstance");
        app.Should().NotContain("TruckMate_ECOSpices_SingleInstance");
        app.Should().NotContain("TruckMate_DIMO");
        script.Should().Contain("AppMutex=Global\\TruckMate_Consarc_SingleInstance");
    }

    [Fact]
    public void RuntimePaths_LiveUnderTheConsarcProgramDataFolder_AndNoOtherCustomers()
    {
        var paths = ReadRepoFile("src", "TruckMate.Infrastructure", "System", "TruckMateRuntimePaths.cs");

        paths.Should().Contain("\"TruckMate_Consarc\"");
        paths.Should().NotContain("ECOSpices");
    }

    [Fact]
    public void AppSettings_HasTheExactConsarcLocalDbConnectionString_AndNoSecretsOrPlaintextPassword()
    {
        using var document = JsonDocument.Parse(ReadRepoFile("src", "TruckMate.Presentation.Wpf", "appsettings.json"));
        var root = document.RootElement;

        root.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString().Should().Be(
            @"Server=(localdb)\MSSQLLocalDB;Database=" + ConsarcDatabase + @";Trusted_Connection=True;TrustServerCertificate=True;" +
            "MultipleActiveResultSets=True;Connection Timeout=30");
        root.GetProperty("Workers").GetProperty("OutputJobsEnabled").GetBoolean().Should().BeTrue();
        root.GetProperty("FileStorage").GetProperty("BasePath").GetString().Should().Be(@"C:\ProgramData\TruckMate_Consarc\PDF");

        var superAdmin = root.GetProperty("SuperAdmin");
        StartupReadinessEvaluator.IsWellFormedBcryptHash(superAdmin.GetProperty("PasswordHash").GetString())
            .Should().BeTrue("the Super Admin bootstrap uses a BCrypt hash, never a plaintext password");
        superAdmin.TryGetProperty("Password", out _).Should().BeFalse();

        var text = root.GetRawText();
        text.Should().NotContainEquivalentOf("apikey");
        text.Should().NotContainEquivalentOf("bearer");
    }

    [Fact]
    public void AppSettings_CarriesNoErpEndpointOrCredential_AndErpStaysOffUntilConfigured()
    {
        using var document = JsonDocument.Parse(ReadRepoFile("src", "TruckMate.Presentation.Wpf", "appsettings.json"));
        var names = document.RootElement.EnumerateObject().Select(x => x.Name).ToList();

        names.Should().BeEquivalentTo(new[] { "ConnectionStrings", "Workers", "FileStorage", "SuperAdmin" },
            "any other section (ERP, Odoo, API keys, ...) would be an inherited runtime endpoint or credential");

        var text = document.RootElement.GetRawText();
        text.Should().NotContainEquivalentOf("odoo");
        text.Should().NotContainEquivalentOf("http");
    }

    [Fact]
    public void TheBuildScript_ExpectsTheSameDatabaseAsAppSettings_AndRefusesOtherCustomerValues()
    {
        var build = ReadRepoFile("Installer", "Build-ConsarcRelease.ps1");
        using var document = JsonDocument.Parse(ReadRepoFile("src", "TruckMate.Presentation.Wpf", "appsettings.json"));
        var connection = document.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString()!;

        build.Should().Contain("'" + connection + "'");
        build.Should().Contain("TruckMate-Consarc-Setup.iss");
        build.Should().Contain("$version     = '1.0.2'");
        build.Should().Contain("TruckMate_Consarc_UAT_Setup_v${version}");
        build.Should().Contain("must not carry ERP/Odoo endpoints or credentials");
        build.Should().Contain(@"C:\ProgramData\TruckMate_Consarc\PDF");
    }

    [Fact]
    public void TheShippedApplicationFiles_NameNoOtherCustomer()
    {
        var root = RepoRoot();
        var files = new[]
        {
            Path.Combine(root, "src", "TruckMate.Presentation.Wpf", "appsettings.json"),
            Path.Combine(root, "src", "TruckMate.Presentation.Wpf", "App.xaml.cs"),
            Path.Combine(root, "src", "TruckMate.Infrastructure", "System", "TruckMateRuntimePaths.cs"),
            Path.Combine(root, "Installer", ConsarcInstaller),
        };

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            OtherCustomerPattern.IsMatch(text).Should().BeFalse($"{Path.GetFileName(file)} must not name another customer");
        }
    }

    [Fact]
    public void Startup_CreatesTheDatabaseThroughMigrations_NeverEnsureCreatedOrScripts()
    {
        var app = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "App.xaml.cs");

        app.Should().Contain("MigrateAsync");
        app.Should().Contain("DatabaseStartupPlanner.Plan");
        app.Should().NotContain("EnsureCreated");

        var infrastructure = Directory.GetFiles(
            Path.Combine(RepoRoot(), "src", "TruckMate.Infrastructure"), "*.cs", SearchOption.AllDirectories)
            .Where(x => !x.Contains(Path.DirectorySeparatorChar + "Migrations" + Path.DirectorySeparatorChar) &&
                        !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));
        infrastructure.Should().NotContain(x => File.ReadAllText(x).Contains("EnsureCreated"));
    }

    [Fact]
    public void Installer_NeverShipsOrCreatesDatabaseFiles()
    {
        var script = ReadRepoFile("Installer", ConsarcInstaller);

        script.Should().Contain("*.mdf").And.Contain("*.ldf", "database files are explicitly excluded from the package");
        Regex.IsMatch(script, @"Name:\s*""\{commonappdata\}\\\{#MyDataFolder\}\\Database""").Should().BeFalse(
            "SQL Express manages its own data files");
        script.Should().Contain(@"Backups\Database");
    }

    [Fact]
    public void Installer_NeverBundlesConfigurationSecrets_OrTheReleaseSecretsFile()
    {
        var script = ReadRepoFile("Installer", ConsarcInstaller);

        script.Should().NotContain("consarc-release-secrets");
        script.Should().NotContain("CONSARC-RELEASE-SECRETS");
        script.Should().Contain("Password={#SetupPassword}", "the setup password is supplied at build time, not stored in the script");
        Regex.IsMatch(script, @"(?im)^#define\s+SetupPassword\s+""[^""]+""").Should().BeFalse();
    }

    [Fact]
    public void Installer_ChecksForLocalDb_DoesNotCreateTheDatabaseFolder_AndHasNoSqlExpressServiceLogic()
    {
        var script = ReadRepoFile("Installer", ConsarcInstaller);

        script.Should().Contain("function LocalDbAvailable()");
        script.Should().Contain("ALLOWMISSINGLOCALDB");
        script.Should().Contain("SqlLocalDB.msi");
        script.Should().NotContain("GrantSqlBackupAccess").And.NotContain("MSSQL$SQLEXPRESS");
        Regex.IsMatch(script, @"(?m)^Name:\s*""\{commonappdata\}\\\{#MyDataFolder\}\\Database""").Should().BeFalse(
            "the application creates the Database folder itself, owned by the operator's Windows account");
    }

    [Fact]
    public void Installer_NeverBundlesTheLocalDbPackageInTheRepository_OrAnyDatabaseFile()
    {
        var installer = Path.Combine(RepoRoot(), "Installer");
        Directory.GetFiles(installer, "*.*", SearchOption.AllDirectories)
            .Where(x => !x.Contains(Path.DirectorySeparatorChar + "Output" + Path.DirectorySeparatorChar))
            .Should().NotContain(x => x.EndsWith(".mdf", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".ldf", StringComparison.OrdinalIgnoreCase) ||
                                       x.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadRepoFile(params string[] relativeParts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(relativeParts).ToArray()));

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        directory.Should().NotBeNull("the test must run from inside the repository (TruckMate.sln not found)");
        return directory!.FullName;
    }
}
