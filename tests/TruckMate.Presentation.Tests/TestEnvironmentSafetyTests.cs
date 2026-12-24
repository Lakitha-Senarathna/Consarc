using System.IO;
using System.Windows;
using FluentAssertions;
using TruckMate.Infrastructure.System;

namespace TruckMate.Presentation.Tests;

/// <summary>
/// Guards the safety of the UI test environment itself. These tests exist because a UI test host that creates the real
/// TruckMate App would run its start-up (database connection, background workers, indicator) inside the test process.
/// </summary>
public sealed class TestEnvironmentSafetyTests
{
    [Fact]
    public Task TheTestHost_NeverCreatesTheRealApplication() => WpfTestHost.RunAsync(() =>
    {
        var current = System.Windows.Application.Current;

        current.Should().NotBeNull();
        current!.GetType().FullName.Should().NotBe("TruckMate.Presentation.Wpf.App");
        current.GetType().Name.Should().Be("TestApplication");
    });

    [Fact]
    public async Task TheTestHost_NeverRunsTheApplicationStartUp_NoStartUpLogIsEverWritten()
    {
        await WpfTestHost.RunAsync(() => { });
        await Task.Delay(500); // start-up would have logged within this time

        var logs = TruckMateRuntimePaths.LogDirectory;
        (Directory.Exists(logs) ? Directory.GetFiles(logs, "startup-*.log") : Array.Empty<string>())
            .Should().BeEmpty("App.OnStartup writes a start-up log; it must never run in a test");
    }

    [Fact]
    public void AllRuntimeFolders_AreRedirectedToAThrowawayFolder_NeverTheRealCustomerFolder()
    {
        TruckMateRuntimePaths.RootDirectory.Should().Be(TestEnvironment.DataRoot);

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        foreach (var path in new[]
                 {
                     TruckMateRuntimePaths.RootDirectory, TruckMateRuntimePaths.ConfigDirectory, TruckMateRuntimePaths.LogDirectory,
                     TruckMateRuntimePaths.PdfDirectory, TruckMateRuntimePaths.BackupDirectory, TruckMateRuntimePaths.AnprSettingsFile
                 })
        {
            path.Should().NotStartWith(Path.Combine(programData, "TruckMate"), "tests never touch any customer's ProgramData folder");
        }
    }

    [Fact]
    public void TheTestOutput_ContainsNoRealDatabaseConfiguration()
    {
        File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.json")).Should().BeFalse(
            "the WPF project's appsettings.json holds a real SQL Server connection string and must never sit next to the tests");
    }
}
