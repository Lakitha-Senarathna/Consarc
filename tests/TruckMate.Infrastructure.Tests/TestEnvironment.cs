using System.IO;
using System.Runtime.CompilerServices;
using TruckMate.Infrastructure.System;

namespace TruckMate.Infrastructure.Tests;

/// <summary>
/// Runs before any test code. Every TruckMate runtime folder (logs, config, PDFs, backups) is redirected to a throw-away
/// folder for the whole test process, so no test can ever read or write the real customer folder under ProgramData.
/// </summary>
internal static class TestEnvironment
{
    public static string DataRoot { get; } = Path.Combine(Path.GetTempPath(), "truckmate-tests-" + Environment.ProcessId);

    [ModuleInitializer]
    internal static void Isolate()
    {
        Environment.SetEnvironmentVariable(TruckMateRuntimePaths.DataRootOverrideVariable, DataRoot);
    }
}
