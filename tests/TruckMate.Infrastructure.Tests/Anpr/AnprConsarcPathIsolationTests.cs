using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.DependencyInjection;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.System;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>
/// This build is the Consarc customer's. Its ANPR configuration (and every other runtime folder) must live in the Consarc
/// ProgramData folder, and nothing of it may be shared with Eco Spices or any other customer installation.
/// </summary>
public sealed class AnprConsarcPathIsolationTests
{
    // Other customers' ProgramData folders on a workstation (see the installers and the legacy shared folder).
    private static readonly string[] OtherCustomerFolders =
    {
        "TruckMate", "TruckMate_ECOSpices", "TruckMate_EcoSolution", "TruckMate_DIMO", "TruckMate_Newro",
        "TruckMate_PGP", "TruckMate_Swissteck"
    };

    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    [Fact]
    public void TheCustomerFolder_IsTheConsarcFolder()
    {
        TruckMateRuntimePaths.CustomerDataFolderName.Should().Be("TruckMate_Consarc");
    }

    [Fact]
    public void WithoutAnOverride_TheRoot_IsTheConsarcFolderDirectlyUnderProgramData()
    {
        TruckMateRuntimePaths.ResolveRoot(null).Should().Be(Path.Combine(ProgramData, "TruckMate_Consarc"));
        TruckMateRuntimePaths.ResolveRoot("   ").Should().Be(Path.Combine(ProgramData, "TruckMate_Consarc"));
    }

    [Fact]
    public void TheConsarcRoot_IsNeitherEqualToNorInsideNorAParentOfAnyOtherCustomersFolder()
    {
        var consarc = Path.GetFullPath(TruckMateRuntimePaths.ResolveRoot(null)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var other in OtherCustomerFolders)
        {
            var otherRoot = Path.GetFullPath(Path.Combine(ProgramData, other)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            consarc.Should().NotBe(otherRoot, other);
            consarc.StartsWith(otherRoot, StringComparison.OrdinalIgnoreCase).Should().BeFalse($"Consarc must not live inside {other}");
            otherRoot.StartsWith(consarc, StringComparison.OrdinalIgnoreCase).Should().BeFalse($"{other} must not live inside Consarc");
        }
    }

    [Fact]
    public void TheAnprFile_TheAnprLog_AndEveryOtherRuntimeFolder_AreUnderTheSingleCustomerRoot()
    {
        var root = TruckMateRuntimePaths.RootDirectory;

        Path.GetRelativePath(root, TruckMateRuntimePaths.AnprSettingsFile).Should().Be(Path.Combine("Config", "anpr-camera.json"));
        Path.GetRelativePath(root, TruckMateRuntimePaths.ConfigDirectory).Should().Be("Config");
        Path.GetRelativePath(root, TruckMateRuntimePaths.LogDirectory).Should().Be("Logs");
        Path.GetRelativePath(root, TruckMateRuntimePaths.PdfDirectory).Should().Be("PDF");
        Path.GetRelativePath(root, TruckMateRuntimePaths.BackupDirectory).Should().Be("Backups");
        Path.GetRelativePath(root, TruckMateRuntimePaths.ExportDirectory).Should().Be("Exports");

        TruckMateRuntimePaths.AnprSettingsFileName.Should().Be("anpr-camera.json");
    }

    [Theory]
    [InlineData(@"relative\folder")]
    [InlineData("TruckMate_ECOSpices")]
    [InlineData(@"..\TruckMate_ECOSpices")]
    public void AnOverrideThatIsNotAFullyQualifiedPath_IsIgnored(string overrideRoot)
    {
        TruckMateRuntimePaths.ResolveRoot(overrideRoot).Should().Be(Path.Combine(ProgramData, "TruckMate_Consarc"));
    }

    [Fact]
    public void AFullyQualifiedOverride_IsHonoured_ForDevelopmentAndTests()
    {
        var path = Path.Combine(Path.GetTempPath(), "somewhere");

        TruckMateRuntimePaths.ResolveRoot(path).Should().Be(path);
    }

    [Fact]
    public void TheRegisteredAnprSettingsFile_IsTheConsarcDefinition_NotAHardCodedPath()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\unused;Database=unused" })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<AnprSettingsFileOptions>();

        options.FilePath.Should().Be(TruckMateRuntimePaths.AnprSettingsFile);
        Path.GetFileName(options.FilePath).Should().Be("anpr-camera.json");
        Path.GetFileName(Path.GetDirectoryName(options.FilePath)).Should().Be("Config");
        options.FilePath.Should().NotContainEquivalentOf("ECOSpices").And.NotContainEquivalentOf("EcoSolution");
    }

    [Fact]
    public void NoAnprSourceFile_NamesAnotherCustomer_Or_HardCodesAProgramDataPath()
    {
        var root = FindRepoRoot();
        var files = new[]
            {
                Path.Combine(root, "src", "TruckMate.Infrastructure", "Anpr"),
                Path.Combine(root, "src", "TruckMate.Application", "Anpr"),
                Path.Combine(root, "src", "TruckMate.Application", "Abstractions", "Anpr"),
                Path.Combine(root, "src", "TruckMate.Application", "Features", "Anpr")
            }
            .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories))
            .ToList();
        files.Should().NotBeEmpty();

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            text.Should().NotContainEquivalentOf("ECOSpices", file);
            text.Should().NotContainEquivalentOf("EcoSolution", file);
            text.Should().NotContain("CommonApplicationData", $"{file} must use TruckMateRuntimePaths for every location");
            Regex.IsMatch(text, @"[A-Za-z]:\\\\").Should().BeFalse($"{file} must not contain a literal drive path");
        }

        var registration = File.ReadAllText(Path.Combine(root, "src", "TruckMate.Infrastructure", "DependencyInjection", "InfrastructureServiceRegistration.cs"));
        registration.Should().NotContain("anpr-camera.json", "the file name lives in TruckMateRuntimePaths only");
        registration.Should().Contain("TruckMateRuntimePaths.AnprSettingsFile");
    }

    // ---- credentials cannot be replayed between customers -------------------------------------------------------

    [Fact]
    [global::System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void CredentialsProtectedForEcoSpices_CannotBeReadByConsarc_AndViceVersa()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var consarc = new AnprDpapiSecretProtector();
        var ecoSpicesEntropy = Encoding.UTF8.GetBytes("TruckMate_ECOSpices|ANPR.CameraCredentials|v1");

        var ecoBlob = Convert.ToBase64String(global::System.Security.Cryptography.ProtectedData.Protect(
            Encoding.UTF8.GetBytes("{\"password\":\"x\"}"), ecoSpicesEntropy, global::System.Security.Cryptography.DataProtectionScope.LocalMachine));
        var consarcBlob = consarc.Protect("{\"password\":\"y\"}");

        var readEco = () => consarc.Unprotect(ecoBlob);
        readEco.Should().Throw<global::System.Security.Cryptography.CryptographicException>("an Eco Spices blob must be useless to Consarc");

        var readConsarcAsEco = () => global::System.Security.Cryptography.ProtectedData.Unprotect(
            Convert.FromBase64String(consarcBlob), ecoSpicesEntropy, global::System.Security.Cryptography.DataProtectionScope.LocalMachine);
        readConsarcAsEco.Should().Throw<global::System.Security.Cryptography.CryptographicException>("a Consarc blob must be useless to Eco Spices");
    }

    [Fact]
    public async Task TwoCustomerRoots_NeverShareAnprSettings()
    {
        var consarcRoot = Path.Combine(Path.GetTempPath(), "truckmate-iso-" + Guid.NewGuid().ToString("N"), "TruckMate_Consarc");
        var otherRoot = Path.Combine(Path.GetTempPath(), "truckmate-iso-" + Guid.NewGuid().ToString("N"), "TruckMate_Other");

        try
        {
            var consarcStore = new AnprSettingsFileStore(new FakeProtector(), new AnprSettingsFileOptions(
                Path.Combine(consarcRoot, "Config", "anpr-camera.json"), restrictFileAccess: false));
            var otherStore = new AnprSettingsFileStore(new FakeProtector(), new AnprSettingsFileOptions(
                Path.Combine(otherRoot, "Config", "anpr-camera.json"), restrictFileAccess: false));

            await consarcStore.SaveAsync(new TruckMate.Application.Anpr.AnprCameraSettings(
                true, "http://10.0.0.5/x", "consarc-user", "pw", TruckMate.Application.Anpr.AnprAuthenticationMode.Digest, 300));

            (await otherStore.LoadAsync()).Settings.IsEnabled.Should().BeFalse("another customer's workstation starts disabled");
            Directory.Exists(otherRoot).Should().BeFalse("saving for Consarc never creates or touches another customer's folder");
            (await consarcStore.LoadAsync()).Settings.StalePlateProtectionSeconds.Should().Be(300);
        }
        finally
        {
            foreach (var root in new[] { consarcRoot, otherRoot })
            {
                var top = Path.GetDirectoryName(root)!;
                if (Directory.Exists(top))
                    Directory.Delete(top, recursive: true);
            }
        }
    }

    private sealed class FakeProtector : TruckMate.Application.Abstractions.Security.ISecretProtector
    {
        public string Protect(string plainText) => "p:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        public string Unprotect(string protectedText) => Encoding.UTF8.GetString(Convert.FromBase64String(protectedText[2..]));
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (TruckMate.sln) not found.");
    }
}
