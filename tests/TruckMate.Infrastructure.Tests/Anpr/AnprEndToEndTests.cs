using System.Text;
using FluentAssertions;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>
/// Save settings in the screen's service, "restart the application" (a brand new service instance on the same settings
/// file) and watch the camera connection come back by itself. Real file store, real configuration service, real HTTP.
/// </summary>
public sealed class AnprEndToEndTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "truckmate-anpr-e2e-" + Guid.NewGuid().ToString("N"));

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

    private sealed class TestProtector : ISecretProtector
    {
        public string Protect(string plainText) => "p:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        public string Unprotect(string protectedText) => Encoding.UTF8.GetString(Convert.FromBase64String(protectedText[2..]));
    }

    private sealed class SuperAdminContext : IUserContext
    {
        public CurrentUser GetCurrentUser() => new() { UserId = 1, Username = "root", RoleId = AccessPolicy.SuperAdminRoleId, IsAuthenticated = true };
        public void SetCurrentUser(CurrentUser user) { }
        public void Clear() { }
    }

    private AnprSettingsFileStore NewStore() =>
        new(new TestProtector(), new AnprSettingsFileOptions(Path.Combine(_directory, "Config", "anpr-camera.json"), restrictFileAccess: false));

    /// <summary>One "run" of the application: a store, a service, the screen's configuration service and the host hook.</summary>
    private sealed class AppRun : IAsyncDisposable
    {
        public AppRun(AnprSettingsFileStore store)
        {
            Harness = new AnprServiceHarness();
            Store = store;
            Configuration = new AnprConfigurationService(store, Harness.Service, new SuperAdminContext(), NullAnprEventLog.Instance);
            Host = new AnprHostedService(new StoreBackedService(Harness.Service, store));
        }

        public AnprServiceHarness Harness { get; }
        public AnprSettingsFileStore Store { get; }
        public AnprConfigurationService Configuration { get; }
        public AnprHostedService Host { get; }

        public async ValueTask DisposeAsync()
        {
            await Host.StopAsync(CancellationToken.None);
            Host.Dispose();
            await Harness.DisposeAsync();
        }
    }

    /// <summary>The production service reads settings from its store on start; the harness service uses a fake store, so bridge it.</summary>
    private sealed class StoreBackedService : TruckMate.Application.Abstractions.Anpr.IAnprCameraService
    {
        private readonly AnprCameraService _inner;
        private readonly TruckMate.Application.Abstractions.Anpr.IAnprSettingsStore _store;

        public StoreBackedService(AnprCameraService inner, TruckMate.Application.Abstractions.Anpr.IAnprSettingsStore store)
        {
            _inner = inner;
            _store = store;
        }

        public AnprServiceStatus Status => _inner.Status;
        public event EventHandler<AnprPlateDetection>? PlateDetected { add => _inner.PlateDetected += value; remove => _inner.PlateDetected -= value; }
        public event EventHandler<AnprServiceStatus>? StatusChanged { add => _inner.StatusChanged += value; remove => _inner.StatusChanged -= value; }

        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            var loaded = await _store.LoadAsync(cancellationToken);
            await _inner.ApplyConfigurationAsync(loaded.Settings, cancellationToken);
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => _inner.StopAsync(cancellationToken);
        public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) => _inner.ApplyConfigurationAsync(settings, cancellationToken);
        public Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) => _inner.TestConnectionAsync(settings, cancellationToken);
    }

    private static AnprConfigurationRequest Request(FakeCameraServer server, bool enabled = true) => new()
    {
        IsEnabled = enabled,
        CameraApiUrl = server.Url.ToString(),
        Username = "admin",
        NewPassword = "secret",
        AuthenticationMode = AnprAuthenticationMode.Digest
    };

    [Fact]
    public async Task SavedConfiguration_ReconnectsAfterARestart_AndStaysOffWhenDisabled()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;

        // ---- run 1: the administrator configures and enables ANPR in the settings screen --------------------------
        await using (var run1 = new AppRun(NewStore()))
        {
            var saved = await run1.Configuration.SaveAsync(Request(server));
            saved.IsSuccess.Should().BeTrue(saved.Error);

            (await run1.Harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
            (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();
        }

        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue("closing the application closes the camera connection");

        // The password is not readable in the settings file.
        var fileText = await File.ReadAllTextAsync(Path.Combine(_directory, "Config", "anpr-camera.json"));
        fileText.Should().NotContain("secret");

        // ---- run 2: the application starts again, nobody opens the settings screen ---------------------------------
        await using (var run2 = new AppRun(NewStore()))
        {
            await run2.Host.StartAsync(CancellationToken.None); // returns immediately

            (await run2.Harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue("saved and enabled means it reconnects on start-up");
            (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();

            await server.BroadcastAsync(AnprTestData.AnprEventWithPicture("ab-4321"));
            (await run2.Harness.WaitForPlatesAsync(1)).Should().BeTrue();
            run2.Harness.Plates.Single().Plate.Should().Be("AB-4321");

            // The administrator disables ANPR; the camera configuration itself is kept.
            var configuration = (await run2.Configuration.GetConfigurationAsync()).Value!;
            configuration.HasStoredPassword.Should().BeTrue();
            var disabled = await run2.Configuration.SaveAsync(new AnprConfigurationRequest
            {
                IsEnabled = false,
                CameraApiUrl = configuration.CameraApiUrl,
                Username = configuration.Username,
                NewPassword = null,
                AuthenticationMode = configuration.AuthenticationMode
            });
            disabled.IsSuccess.Should().BeTrue();
            (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue();
        }

        // ---- run 3: disabled stays disabled, with no connection attempt --------------------------------------------
        var connectionsBefore = server.TotalConnections;
        await using (var run3 = new AppRun(NewStore()))
        {
            await run3.Host.StartAsync(CancellationToken.None);
            await Task.Delay(300);

            run3.Harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
            run3.Harness.Service.ConnectionAttempts.Should().Be(0);
            server.TotalConnections.Should().Be(connectionsBefore);

            var kept = (await run3.Configuration.GetConfigurationAsync()).Value!;
            kept.IsEnabled.Should().BeFalse();
            kept.CameraApiUrl.Should().Be(server.Url.ToString(), "retain the saved camera configuration while disabled");
            kept.HasStoredPassword.Should().BeTrue();
        }
    }
}
