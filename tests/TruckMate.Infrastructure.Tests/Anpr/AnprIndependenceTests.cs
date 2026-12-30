using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.DependencyInjection;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>
/// The ANPR feature must keep working with SQL Server down: it has no database dependency of any kind, not even for error
/// reporting. These tests prove it by structure, and by running the real composition with a database that throws.
/// </summary>
public sealed class AnprIndependenceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "truckmate-anpr-indep-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static readonly string[] ForbiddenNamespaces =
    {
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.SqlClient",
        "System.Data.SqlClient",
        "TruckMate.Infrastructure.Persistence",
        "TruckMate.Application.Abstractions.Persistence"
    };

    private static IEnumerable<Type> TypesIn(Assembly assembly, string namespacePrefix) =>
        assembly.GetTypes().Where(t => (t.Namespace ?? string.Empty).StartsWith(namespacePrefix, StringComparison.Ordinal));

    private static IEnumerable<Type> SignatureTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var field in type.GetFields(all))
            yield return field.FieldType;
        foreach (var property in type.GetProperties(all))
            yield return property.PropertyType;
        foreach (var constructor in type.GetConstructors(all))
            foreach (var parameter in constructor.GetParameters())
                yield return parameter.ParameterType;
        foreach (var method in type.GetMethods(all))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters())
                yield return parameter.ParameterType;
        }
    }

    private static IEnumerable<Type> Flatten(Type type)
    {
        yield return type;
        if (type.IsGenericType)
            foreach (var argument in type.GetGenericArguments().SelectMany(Flatten))
                yield return argument;
        if (type.HasElementType)
            foreach (var element in Flatten(type.GetElementType()!))
                yield return element;
    }

    [Theory]
    [InlineData("TruckMate.Infrastructure.Anpr")]
    public void InfrastructureAnprTypes_ReferenceNoDatabaseTypes(string namespacePrefix)
    {
        var offenders = TypesIn(typeof(AnprCameraService).Assembly, namespacePrefix)
            .Where(t => !t.IsDefined(typeof(global::System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .SelectMany(t => SignatureTypes(t).SelectMany(Flatten).Select(x => (Owner: t.Name, Used: x)))
            .Where(x => ForbiddenNamespaces.Any(ns => (x.Used.Namespace ?? string.Empty).StartsWith(ns, StringComparison.Ordinal))
                        || x.Used.Name is "IExceptionLogger")
            .Select(x => $"{x.Owner} -> {x.Used.FullName}")
            .Distinct()
            .ToList();

        offenders.Should().BeEmpty();
    }

    [Fact]
    public void ApplicationAnprTypes_ReferenceNoDatabaseTypes()
    {
        var assembly = typeof(AnprConfigurationService).Assembly;

        var offenders = TypesIn(assembly, "TruckMate.Application.Anpr")
            .Concat(TypesIn(assembly, "TruckMate.Application.Features.Anpr"))
            .Concat(TypesIn(assembly, "TruckMate.Application.Abstractions.Anpr"))
            .Where(t => !t.IsDefined(typeof(global::System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .SelectMany(t => SignatureTypes(t).SelectMany(Flatten).Select(x => (Owner: t.Name, Used: x)))
            .Where(x => ForbiddenNamespaces.Any(ns => (x.Used.Namespace ?? string.Empty).StartsWith(ns, StringComparison.Ordinal))
                        || x.Used.Name is "IExceptionLogger" or "IUnitOfWork")
            .Select(x => $"{x.Owner} -> {x.Used.FullName}")
            .Distinct()
            .ToList();

        offenders.Should().BeEmpty();
    }

    // ---- the real composition, with a database that must never be touched ---------------------------------------

    private sealed class ExplodingDbContextFactory : IDbContextFactory<TruckMateDbContext>
    {
        public int CreateCalls;

        public TruckMateDbContext CreateDbContext()
        {
            Interlocked.Increment(ref CreateCalls);
            throw new InvalidOperationException("The ANPR feature must not touch the database.");
        }

        public Task<TruckMateDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CreateCalls);
            throw new InvalidOperationException("The ANPR feature must not touch the database.");
        }
    }

    private ServiceProvider BuildProvider(ExplodingDbContextFactory database)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                // A SQL Server that does not exist: any attempt to use it would fail (and be counted below).
                ["ConnectionStrings:DefaultConnection"] = "Server=tcp:127.0.0.1,1;Database=Unreachable;Connect Timeout=1;Trusted_Connection=True"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);

        // Isolate the files (never the real ProgramData), keep everything else as the application registers it.
        services.AddSingleton(new AnprSettingsFileOptions(Path.Combine(_directory, "Config", "anpr-camera.json"), restrictFileAccess: true));
        services.AddSingleton<IAnprEventLog>(_ => new FileAnprEventLog(Path.Combine(_directory, "Logs")));
        services.AddSingleton<IDbContextFactory<TruckMateDbContext>>(database);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task SaveAsSuperAdminAsync(ServiceProvider provider, FakeCameraServer server, bool enabled)
    {
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IUserContext>().SetCurrentUser(new CurrentUser
        {
            UserId = 1,
            Username = "super",
            RoleId = AccessPolicy.SuperAdminRoleId,
            IsAuthenticated = true
        });

        var service = scope.ServiceProvider.GetRequiredService<AnprConfigurationService>();
        var result = await service.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = enabled,
            CameraApiUrl = server.Url.ToString(),
            SnapshotUrl = $"http://127.0.0.1:{server.Port}/ISAPI/Streaming/channels/101/picture",
            Username = "admin",
            NewPassword = "secret",
            AuthenticationMode = AnprAuthenticationMode.Digest
        });

        result.IsSuccess.Should().BeTrue(result.Error);
    }

    [Fact]
    public async Task RealComposition_SavesConnectsPublishesAndRestarts_WithoutEverTouchingTheDatabase()
    {
        if (!OperatingSystem.IsWindows())
            return; // real DPAPI

        await using var camera = FakeCameraServer.Start();
        camera.Auth = FakeCameraServer.AuthKind.Digest;
        var database = new ExplodingDbContextFactory();

        // ---- first run: configure in the settings service, ANPR connects, plates flow --------------------------
        var plates = new List<string>();
        using (var provider = BuildProvider(database))
        {
            var anpr = provider.GetRequiredService<IAnprCameraService>();
            anpr.PlateDetected += (_, d) => { lock (plates) plates.Add(d.Plate); };

            await SaveAsSuperAdminAsync(provider, camera, enabled: true);

            (await AnprServiceHarness.EventuallyAsync(() => anpr.Status.State == AnprConnectionState.Connected)).Should().BeTrue();
            await camera.BroadcastAsync(AnprTestData.AnprEventWithPicture("wp-1234"));
            (await AnprServiceHarness.EventuallyAsync(() => { lock (plates) return plates.Count == 1; })).Should().BeTrue();

            var hosted = provider.GetServices<IHostedService>().OfType<AnprHostedService>().Single();
            await hosted.StopAsync(CancellationToken.None);
            (await camera.WaitForActiveStreamsAsync(0)).Should().BeTrue("stopping the host cancels the listener");
        }

        // ---- second run (application restart): the saved settings start it again, still no database ------------
        using (var provider = BuildProvider(database))
        {
            var anpr = provider.GetRequiredService<IAnprCameraService>();
            var hosted = provider.GetServices<IHostedService>().OfType<AnprHostedService>().Single();

            await hosted.StartAsync(CancellationToken.None);

            (await AnprServiceHarness.EventuallyAsync(() => anpr.Status.State == AnprConnectionState.Connected)).Should().BeTrue();
            (await camera.WaitForActiveStreamsAsync(1)).Should().BeTrue();

            await hosted.StopAsync(CancellationToken.None);
            (await camera.WaitForActiveStreamsAsync(0)).Should().BeTrue();
        }

        database.CreateCalls.Should().Be(0, "no ANPR operation may open a database connection");
        plates.Should().Equal("WP-1234");

        var logText = string.Join("\n", Directory.GetFiles(Path.Combine(_directory, "Logs"), "anpr-*.log").Select(File.ReadAllText));
        logText.Should().Contain("State: Connected");
        logText.Should().NotContain("secret").And.NotContain("WP-1234", "individual plates are not logged");
    }

    [Fact]
    public async Task DatabaseDown_DoesNotStopAnprFromReportingItsOwnProblems()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var database = new ExplodingDbContextFactory();
        await using var offline = FakeCameraServer.Start();
        offline.FixedStatus = 503;
        using var provider = BuildProvider(database);

        await SaveAsSuperAdminAsync(provider, offline, enabled: true);
        var anpr = provider.GetRequiredService<AnprCameraService>();

        (await AnprServiceHarness.EventuallyAsync(() => anpr.Status.LastError is not null, 6000)).Should().BeTrue();
        await anpr.StopAsync();

        database.CreateCalls.Should().Be(0);
        var logText = string.Join("\n", Directory.GetFiles(Path.Combine(_directory, "Logs"), "anpr-*.log").Select(File.ReadAllText));
        logText.Should().Contain("reported an internal error", "failures are recorded in the local ANPR log");
    }

    // ---- local log file ---------------------------------------------------------------------------------------

    [Fact]
    public void EventLog_WritesTrimmedSingleLineEntries()
    {
        var log = new FileAnprEventLog(_directory, () => new DateTime(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc));

        log.Info("State: Connected\r\nsecond line\u0007");
        log.Error("Save failed", new InvalidOperationException("boom\r\ninner detail"));

        var text = File.ReadAllText(Path.Combine(_directory, "anpr-20261117.log"));
        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(2);
        lines[0].Should().Contain("INFO").And.Contain("State: Connected");
        lines[1].Should().Contain("ERROR").And.Contain("InvalidOperationException: boom");
        text.Should().NotContain("   at ", "no stack traces are written");
    }

    [Fact]
    public void EventLog_NeverThrows_EvenWhenTheFolderIsUnusable()
    {
        var log = new FileAnprEventLog(Path.Combine(_directory, "bad\0folder"));

        var act = () =>
        {
            log.Info("hello");
            log.Error("oops", new Exception("x"));
        };

        act.Should().NotThrow();
    }

    [Fact]
    public void EventLog_CapsTheDailySize_AndAnnouncesItOnce()
    {
        var log = new FileAnprEventLog(_directory, () => new DateTime(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc));
        var line = new string('x', 500);

        for (var i = 0; i < 6000; i++)
            log.Info(line);

        var path = Path.Combine(_directory, "anpr-20261117.log");
        new FileInfo(path).Length.Should().BeLessThan(2 * 1024 * 1024 + 4096);
        File.ReadAllText(path).Split("size limit reached").Length.Should().Be(2, "announced exactly once");
    }

    [Fact]
    public void EventLog_RemovesFilesOlderThanTwoWeeks()
    {
        Directory.CreateDirectory(_directory);
        var old = Path.Combine(_directory, "anpr-20260101.log");
        File.WriteAllText(old, "old");
        File.SetLastWriteTimeUtc(old, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var recent = Path.Combine(_directory, "anpr-20261116.log");
        File.WriteAllText(recent, "recent");
        File.SetLastWriteTimeUtc(recent, new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc));

        new FileAnprEventLog(_directory, () => new DateTime(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc)).Info("now");

        File.Exists(old).Should().BeFalse();
        File.Exists(recent).Should().BeTrue();
    }
}
