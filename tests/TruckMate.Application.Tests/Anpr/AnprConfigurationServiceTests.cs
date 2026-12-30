using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Anpr.Services;

namespace TruckMate.Application.Tests.Anpr;

public sealed class AnprConfigurationServiceTests
{
    private const string Url = "http://192.168.1.100/ISAPI/Event/notification/alertStream";

    private sealed class FakeStore : IAnprSettingsStore
    {
        public AnprSettingsLoadResult Stored { get; set; } = AnprSettingsLoadResult.Default;
        public int SaveCalls { get; private set; }
        public AnprCameraSettings? LastSaved { get; private set; }
        public Exception? SaveException { get; set; }
        public List<string> Events { get; } = new();

        public Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Stored);

        public Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            if (SaveException is not null)
                throw SaveException;

            SaveCalls++;
            LastSaved = settings;
            Stored = new AnprSettingsLoadResult(settings, null);
            Events.Add("save");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEventLog : IAnprEventLog
    {
        public List<string> Errors { get; } = new();
        public void Info(string message) { }
        public void Error(string message, Exception? exception = null) => Errors.Add(message);
    }

    private sealed class FakeCamera : IAnprCameraService
    {
        public AnprServiceStatus Status { get; set; } = AnprServiceStatus.Initial;
        public event EventHandler<AnprPlateDetection>? PlateDetected { add { } remove { } }
        public event EventHandler<AnprServiceStatus>? StatusChanged { add { } remove { } }
        public List<AnprCameraSettings> Applied { get; } = new();
        public List<AnprCameraSettings> Tested { get; } = new();
        public Exception? ApplyException { get; set; }
        public FakeStore? Store { get; set; }
        public AnprConnectionTestResult TestResult { get; set; } = new(AnprTestOutcome.Success, "ok");

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            Store?.Events.Add("apply");
            if (ApplyException is not null)
                throw ApplyException;

            Applied.Add(settings);
            return Task.CompletedTask;
        }

        public Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            Tested.Add(settings);
            return Task.FromResult(TestResult);
        }
    }

    private static (AnprConfigurationService Service, FakeStore Store, FakeCamera Camera) Create(int roleId = AccessPolicy.SuperAdminRoleId, bool authenticated = true)
    {
        var store = new FakeStore();
        var camera = new FakeCamera { Store = store };
        var userContext = new Mock<IUserContext>();
        userContext.Setup(u => u.GetCurrentUser()).Returns(new CurrentUser { UserId = 1, Username = "u", RoleId = roleId, IsAuthenticated = authenticated });
        return (new AnprConfigurationService(store, camera, userContext.Object, new FakeEventLog()), store, camera);
    }

    private static AnprConfigurationRequest Request(
        bool enabled = true,
        string url = Url,
        string user = "admin",
        string? password = "secret",
        AnprAuthenticationMode mode = AnprAuthenticationMode.Digest,
        string snapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture") =>
        new() { IsEnabled = enabled, CameraApiUrl = url, SnapshotUrl = snapshotUrl, Username = user, NewPassword = password, AuthenticationMode = mode };

    [Fact]
    public async Task Save_PersistsFirst_ThenAppliesOnce()
    {
        var (service, store, camera) = Create();

        var result = await service.SaveAsync(Request());

        result.IsSuccess.Should().BeTrue();
        store.Events.Should().Equal("save", "apply");
        camera.Applied.Should().ContainSingle();
        camera.Applied[0].IsEnabled.Should().BeTrue();
        camera.Applied[0].Password.Should().Be("secret");
    }

    [Theory]
    [InlineData(AccessPolicy.AdminRoleId)]
    [InlineData(AccessPolicy.AuditorRoleId)]
    [InlineData(AccessPolicy.OperatorRoleId)]
    public async Task Save_IsRestrictedToSuperAdmin(int roleId)
    {
        var (service, store, camera) = Create(roleId);

        var result = await service.SaveAsync(Request());

        result.IsSuccess.Should().BeFalse();
        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task Save_RequiresAnAuthenticatedUser()
    {
        var (service, store, _) = Create(authenticated: false);

        (await service.SaveAsync(Request())).IsSuccess.Should().BeFalse();
        store.SaveCalls.Should().Be(0);
    }

    [Fact]
    public async Task EmbeddedSuperAdmin_IsAllowed()
    {
        var (service, _, camera) = Create(AccessPolicy.EmbeddedSuperAdminRoleId);

        (await service.SaveAsync(Request())).IsSuccess.Should().BeTrue();
        camera.Applied.Should().ContainSingle();
    }

    [Fact]
    public async Task Save_WithInvalidUrl_DoesNotPersistOrRestartTheListener()
    {
        var (service, store, camera) = Create();

        var result = await service.SaveAsync(Request(url: "not a url"));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Camera API URL");
        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task Enabling_WithoutPassword_IsRejected()
    {
        var (service, store, _) = Create();

        var result = await service.SaveAsync(Request(password: null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Password is required");
        store.SaveCalls.Should().Be(0);
    }

    [Fact]
    public async Task BlankPassword_KeepsTheStoredPassword()
    {
        var (service, store, camera) = Create();
        store.Stored = new AnprSettingsLoadResult(new AnprCameraSettings(true, Url, "admin", "stored-secret", AnprAuthenticationMode.Digest), null);

        var result = await service.SaveAsync(Request(password: ""));

        result.IsSuccess.Should().BeTrue();
        store.LastSaved!.Password.Should().Be("stored-secret");
        camera.Applied.Single().Password.Should().Be("stored-secret");
    }

    [Fact]
    public async Task NewPassword_ReplacesTheStoredPassword()
    {
        var (service, store, _) = Create();
        store.Stored = new AnprSettingsLoadResult(new AnprCameraSettings(true, Url, "admin", "old", AnprAuthenticationMode.Digest), null);

        await service.SaveAsync(Request(password: "new"));

        store.LastSaved!.Password.Should().Be("new");
    }

    [Fact]
    public async Task Disabling_IsSavedAndStopsTheListener_EvenWithIncompleteSettings()
    {
        var (service, store, camera) = Create();

        var result = await service.SaveAsync(Request(enabled: false, url: "", user: "", password: null));

        result.IsSuccess.Should().BeTrue();
        store.LastSaved!.IsEnabled.Should().BeFalse();
        camera.Applied.Should().ContainSingle().Which.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Save_WhenPersistenceFails_DoesNotTouchTheRunningListener()
    {
        var (service, store, camera) = Create();
        store.SaveException = new IOException("disk full");

        var result = await service.SaveAsync(Request());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("could not be saved");
        camera.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task Save_WhenRestartFails_ReportsItButKeepsTheSavedSettings()
    {
        var (service, store, camera) = Create();
        camera.ApplyException = new InvalidOperationException("boom");

        var result = await service.SaveAsync(Request());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("saved");
        store.SaveCalls.Should().Be(1);
    }

    [Fact]
    public async Task Save_ReturnsValidationWarnings()
    {
        var (service, _, _) = Create();

        var result = await service.SaveAsync(Request(mode: AnprAuthenticationMode.Basic));

        result.IsSuccess.Should().BeTrue();
        result.Warnings.Should().ContainSingle(w => w.Contains("unencrypted"));
    }

    [Fact]
    public async Task ConcurrentSaves_AreSerialised_SoPersistAndApplyNeverInterleave()
    {
        var (service, store, _) = Create();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => service.SaveAsync(Request(user: $"user{i}"))));

        store.Events.Should().HaveCount(20);
        for (var i = 0; i < store.Events.Count; i += 2)
            store.Events.Skip(i).Take(2).Should().Equal("save", "apply");
    }

    [Fact]
    public async Task GetConfiguration_NeverReturnsThePassword()
    {
        var (service, store, _) = Create();
        store.Stored = new AnprSettingsLoadResult(new AnprCameraSettings(true, Url, "admin", "stored-secret", AnprAuthenticationMode.Basic), null);

        var result = await service.GetConfigurationAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.HasStoredPassword.Should().BeTrue();
        result.Value.Username.Should().Be("admin");
        result.Value.AuthenticationMode.Should().Be(AnprAuthenticationMode.Basic);
        result.Value.ToString().Should().NotContain("stored-secret");
    }

    [Fact]
    public async Task GetConfiguration_DefaultsToDisabled_WhenNothingIsStored()
    {
        var (service, _, _) = Create();

        var result = await service.GetConfigurationAsync();

        result.Value!.IsEnabled.Should().BeFalse();
        result.Value.CameraApiUrl.Should().BeEmpty();
        result.Value.HasStoredPassword.Should().BeFalse();
    }

    [Fact]
    public async Task GetConfiguration_IsRestrictedToSuperAdmin()
    {
        var (service, _, _) = Create(AccessPolicy.AdminRoleId);

        (await service.GetConfigurationAsync()).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task TestConnection_UsesTheEnteredSettings_AndNeverPersistsOrRestarts()
    {
        var (service, store, camera) = Create();

        var result = await service.TestConnectionAsync(Request());

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsSuccess.Should().BeTrue();
        camera.Tested.Should().ContainSingle();
        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task TestConnection_WorksWhileTheServiceIsDisabled_AndFallsBackToTheStoredPassword()
    {
        var (service, store, camera) = Create();
        store.Stored = new AnprSettingsLoadResult(new AnprCameraSettings(false, Url, "admin", "stored", AnprAuthenticationMode.Digest), null);

        await service.TestConnectionAsync(Request(enabled: false, password: null));

        camera.Tested.Single().Password.Should().Be("stored");
    }

    [Fact]
    public async Task TestConnection_WithIncompleteSettings_ReportsInvalidConfigurationWithoutConnecting()
    {
        var (service, _, camera) = Create();

        var result = await service.TestConnectionAsync(Request(url: ""));

        result.Value!.Outcome.Should().Be(AnprTestOutcome.InvalidConfiguration);
        camera.Tested.Should().BeEmpty();
    }

    [Fact]
    public async Task TestConnection_IsRestrictedToSuperAdmin()
    {
        var (service, _, camera) = Create(AccessPolicy.OperatorRoleId);

        (await service.TestConnectionAsync(Request())).IsSuccess.Should().BeFalse();
        camera.Tested.Should().BeEmpty();
    }

    [Fact]
    public async Task DetectionPipeline_Has_NoPersistenceDependency_BeyondTheSettingsStore()
    {
        // The service graph used by the ANPR feature contains no unit of work, repository or DbContext: a detected plate
        // cannot cause a SQL write. Saving settings writes only to the settings store.
        var ctor = typeof(AnprConfigurationService).GetConstructors().Single();
        var dependencies = ctor.GetParameters().Select(p => p.ParameterType).ToArray();

        dependencies.Should().NotContain(t => t.Name.Contains("UnitOfWork") || t.Name.Contains("Repository") || t.Name.Contains("DbContext"));

        var (service, store, _) = Create();
        await service.GetConfigurationAsync();
        store.SaveCalls.Should().Be(0);
    }
}
