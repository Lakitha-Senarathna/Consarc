using System.IO;
using FluentAssertions;
using TruckMate.Infrastructure.System;

namespace TruckMate.Infrastructure.Tests;

public sealed class TestEnvironmentSafetyTests
{
    [Fact]
    public void AllRuntimeFolders_AreRedirectedToAThrowawayFolder_NeverTheRealCustomerFolder()
    {
        TruckMateRuntimePaths.RootDirectory.Should().Be(TestEnvironment.DataRoot);

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        TruckMateRuntimePaths.AnprSettingsFile.Should().NotStartWith(Path.Combine(programData, "TruckMate"));
        TruckMateRuntimePaths.LogDirectory.Should().NotStartWith(Path.Combine(programData, "TruckMate"));
    }
}
