using System.Text.RegularExpressions;
using FluentAssertions;

namespace TruckMate.Infrastructure.Tests;

/// <summary>
/// Static guard over every test project: an automated test must never start the real application (its start-up opens the
/// configured SQL Server database and starts the background workers) and must never name a real customer database.
/// </summary>
public sealed class TestSuiteSafetyGuardTests
{
    // Split literals so this file does not trip its own scan.
    private static readonly Regex RealAppStartUp = new(@"new\s+" + "Truck" + @"Mate\.Presentation\.Wpf\.App\s*\(|new\s+App\s*\(|\bApp\.Main\s*\(", RegexOptions.Compiled);
    private static readonly Regex ProductionDatabase = new(@"Database\s*=\s*TruckMate_(Consarc|ECO)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SqlExpressConnection = new(@"Server\s*=\s*\.?\\+SQLEXPRESS\s*;\s*Database\s*=\s*(?!\w*_Test\b)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    [Fact]
    public void NoTestSource_StartsTheRealApplication()
    {
        foreach (var file in TestSources())
        {
            var text = File.ReadAllText(file);
            RealAppStartUp.IsMatch(text).Should().BeFalse($"{RelativePath(file)} must not instantiate the real App (use the test host)");
        }
    }

    [Fact]
    public void NoTestSource_NamesTheCustomerDatabaseOrAnSqlExpressConnection()
    {
        foreach (var file in TestSources())
        {
            var text = File.ReadAllText(file);
            ProductionDatabase.IsMatch(text).Should().BeFalse($"{RelativePath(file)} must not point at a customer database");
            SqlExpressConnection.IsMatch(text).Should().BeFalse($"{RelativePath(file)} may only use a throw-away *_Test database on the SQL Express instance");
        }
    }

    [Fact]
    public void NoTestProject_CopiesTheRealAppSettingsIntoItsOutput()
    {
        var root = RepoRoot();
        foreach (var project in Directory.GetFiles(Path.Combine(root, "tests"), "*.csproj", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(project);
            var referencesApp = text.Contains("TruckMate.Presentation.Wpf.csproj", StringComparison.OrdinalIgnoreCase);
            if (referencesApp)
                text.Should().Contain(@"Delete Files=""$(OutDir)appsettings.json""",
                    $"{Path.GetFileName(project)} references the WPF project and must remove its appsettings.json from the output");
        }
    }

    private static IEnumerable<string> TestSources()
    {
        var tests = Path.Combine(RepoRoot(), "tests");
        return Directory.GetFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                        !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) &&
                        // These files only compare configuration text or parse connection strings; they never open a connection.
                        !string.Equals(Path.GetFileName(x), nameof(TestSuiteSafetyGuardTests) + ".cs", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(Path.GetFileName(x), "ConsarcReleaseConfigurationTests.cs", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(Path.GetFileName(x), "LocalDbPrerequisiteAndTargetTests.cs", StringComparison.OrdinalIgnoreCase));
    }

    private static string RelativePath(string file) => Path.GetRelativePath(RepoRoot(), file);

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (TruckMate.sln not found.");
    }
}
