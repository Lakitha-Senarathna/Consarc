using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Shared;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;
using TruckMate.Presentation.Wpf.Views.Shared;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;

namespace TruckMate.Presentation.Tests;

// ---------------------------------------------------------------------------------------------------------------------
// In-memory stand-ins for the Application ports. Nothing here touches a database, the network or the real application.
// ---------------------------------------------------------------------------------------------------------------------

internal sealed class GpSettingsRepository : IGatePassSettingsRepository
{
    public ErpGatePassSettings? Row { get; set; }

    public Task<ErpGatePassSettings?> GetForUpdateAsync(CancellationToken cancellationToken = default) => Task.FromResult(Row);
    public Task<ErpGatePassSettings?> GetReadOnlyAsync(CancellationToken cancellationToken = default) => Task.FromResult(Row);

    public Task AddAsync(ErpGatePassSettings settings, CancellationToken cancellationToken = default)
    {
        Row = settings;
        return Task.CompletedTask;
    }
}

internal sealed class GpApiClient : IGatePassApiClient
{
    public List<GatePassHttpRequest> Requests { get; } = new();

    public GatePassHttpResponse Response { get; set; } = new()
    {
        StatusCode = 200,
        Body = "{}",
        Elapsed = TimeSpan.FromMilliseconds(42)
    };

    public Task<GatePassHttpResponse> SendAsync(GatePassHttpRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Task.FromResult(Response);
    }
}

internal sealed class GpProtector : ISecretProtector
{
    public string Protect(string plainText) => "enc:" + plainText;
    public string Unprotect(string protectedText) => protectedText["enc:".Length..];
}

internal sealed class GpAuditRepository : IAuditTrailRepository
{
    public List<AuditTrail> Added { get; } = new();

    public Task AddAsync(AuditTrail entity, CancellationToken cancellationToken = default)
    {
        Added.Add(entity);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyCollection<AuditTrail>> SearchAsync(
        DateTime? fromUtc, DateTime? toUtc, int? userId, string? actionType, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<AuditTrail>>(Array.Empty<AuditTrail>());

    public Task<IReadOnlyCollection<AuditTrail>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<AuditTrail>>(Array.Empty<AuditTrail>());
}

internal sealed class GpUnitOfWork : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
    public void ClearChanges() { }
}

internal sealed class GpClock : IDateTimeProvider
{
    public DateTime Now => new(2026, 11, 18, 10, 0, 0);
    public DateTime UtcNow => Now;
}

internal sealed class GpQueueService : IErpSyncQueueService
{
    public List<ErpSyncQueueItemDto> Items { get; } = new();

    public ErpSyncQueueSummaryDto Summary { get; set; } = new()
    {
        PendingCount = 2,
        ProcessingCount = 1,
        FailedCount = 3,
        PermanentlyFailedCount = 4,
        CancelledCount = 5,
        SucceededCount = 6,
        NeedsReviewCount = 7
    };

    public Task<Result<PagedResult<ErpSyncQueueItemDto>>> SearchAsync(ErpSyncQueueFilter filter, CancellationToken cancellationToken = default)
    {
        var items = Items.Where(x => filter.Status is null || x.Status == filter.Status).Take(filter.PageSize).ToList();
        return Task.FromResult(Result<PagedResult<ErpSyncQueueItemDto>>.Success(new PagedResult<ErpSyncQueueItemDto>(items, items.Count, 1, filter.PageSize)));
    }

    public Task<Result<ErpSyncQueueSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ErpSyncQueueSummaryDto>.Success(Summary));

    public Task<Result<ErpSyncQueueDetailDto>> GetDetailAsync(long id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ErpSyncQueueDetailDto>.Failure("not found"));

    public Task<Result<PagedResult<ErpOperationalQueueItemDto>>> SearchOperationalAsync(int pageNumber = 1, int pageSize = 50, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result> RetryAsync(long id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Result> CancelAsync(long id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Result> RegenerateAsync(long id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Result<ErpQueueAttentionDto>> GetAttentionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Result<int>> RetryAllEligibleAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class GpHarness
{
    public GpHarness(int roleId = AccessPolicy.SuperAdminRoleId, ErpGatePassSettings? row = null)
    {
        Repository = new GpSettingsRepository { Row = row };
        Api = new GpApiClient();
        Logger = new FakeExceptionLogger();
        Service = new GatePassSettingsService(
            Repository, Api, new GpProtector(), new GpAuditRepository(), new GpUnitOfWork(),
            new FakeUserContext(roleId), new GpClock());
        ViewModel = new SuperAdminGatePassErpViewModel(Service, new DialogService(), Logger);
    }

    public GpSettingsRepository Repository { get; }
    public GpApiClient Api { get; }
    public FakeExceptionLogger Logger { get; }
    public GatePassSettingsService Service { get; }
    public SuperAdminGatePassErpViewModel ViewModel { get; }

    public static ErpGatePassSettings StoredRow(string encryptedKey = "enc:stored-secret", DateTime? expiresOn = null)
    {
        var now = new GpClock().Now;
        var json = GatePassConfiguration.Default().ToJson();
        var row = ErpGatePassSettings.Create(json, now);
        row.Update(true, "https://erp.example.com/api/v1", expiresOn, json, "admin", now);
        row.StoreEncryptedApiKey(encryptedKey, "admin", now);
        return row;
    }

    public static async Task IdleAsync(SuperAdminGatePassErpViewModel viewModel)
    {
        var watch = Stopwatch.StartNew();
        while (viewModel.IsBusy && watch.Elapsed < TimeSpan.FromSeconds(10))
            await Task.Delay(10);

        // The command object clears its own "executing" flag a moment after the view model reports idle.
        await Task.Delay(30);
        viewModel.IsBusy.Should().BeFalse("the command should have finished");
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// The editor model: pure, no services, no dispatcher.
// ---------------------------------------------------------------------------------------------------------------------

public sealed class GatePassConfigEditorModelTests
{
    private static GatePassConfiguration Customised()
    {
        var config = GatePassConfiguration.Default();
        config.TimeoutSeconds = 45;
        config.Endpoints.Ping = new GatePassEndpoint("/health", "GET");
        config.Endpoints.DispatchTare = new GatePassEndpoint("/dispatch/tare", "PUT");
        config.LookupVehicleParameter = "plate";
        config.RecordSelectionParameter = "record_id";
        config.Get.DriverName = "data.driver.name";
        config.Get.State = "data.state";
        config.Get.AllowedStates = new List<string> { "approved", "ready" };
        config.Collection.TareGatePassField = "gate_pass_no";
        config.Collection.GrossTimestampField = "weighed_at";
        config.Dispatch.GrossRecordField = "weighbridge_no";
        config.FlowRules.Add(new GatePassFlowRule("transfer", "internal", GatePassDocumentKind.Dispatch, "IT"));
        config.Retry.MaxAttempts = 7;
        config.Responses.BusyCodes = new List<string> { "busy", "locked" };
        return config;
    }

    [Fact]
    public void Default_RoundTripsUnchanged()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(GatePassConfiguration.Default());

        model.ToConfiguration().ToJson().Should().Be(GatePassConfiguration.Default().ToJson());
    }

    [Fact]
    public void CustomisedConfiguration_RoundTripsUnchanged_IncludingPartsTheScreenDoesNotEdit()
    {
        var source = Customised();
        var model = new GatePassConfigEditorModel();
        model.Load(source);

        var rebuilt = model.ToConfiguration();

        rebuilt.ToJson().Should().Be(source.ToJson());
        rebuilt.Retry.MaxAttempts.Should().Be(7);
        rebuilt.Responses.BusyCodes.Should().Equal("busy", "locked");
        rebuilt.Get.AllowedStates.Should().Equal("approved", "ready");
    }

    [Fact]
    public void Editing_NeverMutatesTheLoadedConfiguration_AndBuildsANewObject()
    {
        var source = Customised();
        var snapshot = source.ToJson();
        var model = new GatePassConfigEditorModel();
        model.Load(source);

        model.TimeoutSeconds = 60;
        model.Endpoints[0].Path = "/changed";
        model.GetFields.First(x => x.Key == "VehicleNumber").Path = "data.plate";
        model.AddRule();
        model.AllowedStatesText = "x; y,x";

        source.ToJson().Should().Be(snapshot, "the loaded object must stay untouched");

        var rebuilt = model.ToConfiguration();
        rebuilt.Should().NotBeSameAs(source);
        rebuilt.TimeoutSeconds.Should().Be(60);
        rebuilt.Endpoints.Ping.Path.Should().Be("/changed");
        rebuilt.Get.VehicleNumber.Should().Be("data.plate");
        rebuilt.Get.AllowedStates.Should().Equal("x", "y");
        rebuilt.FlowRules.Should().HaveCount(source.FlowRules.Count + 1);

        model.ToConfiguration().Should().NotBeSameAs(rebuilt);
    }

    [Fact]
    public void AddRule_AndRemoveRule_ChangeTheRuleList()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(GatePassConfiguration.Default());
        var before = model.FlowRules.Count;

        var row = model.AddRule();
        row.Flow = "transfer";
        row.Direction = "IT";
        row.Document = GatePassDocumentKind.Dispatch;

        model.FlowRules.Should().HaveCount(before + 1);
        var rule = model.ToConfiguration().FlowRules.Last();
        rule.Flow.Should().Be("transfer");
        rule.Direction.Should().Be("IT");
        rule.Document.Should().Be("Dispatch");

        model.RemoveRule(row).Should().BeTrue();
        model.RemoveRule(row).Should().BeFalse();
        model.RemoveRule(null).Should().BeFalse();
        model.FlowRules.Should().HaveCount(before);
    }

    [Fact]
    public void ABlankFlowRule_IsKept_SoTheValidatorCanShowItToTheUser()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(GatePassConfiguration.Default());
        model.AddRule();

        var errors = GatePassConfigurationValidator.Validate(model.ToConfiguration());

        errors.Should().Contain("Every IN/OUT rule needs an ERP flow value.");
    }

    [Fact]
    public void ReadyToWeigh_IsRequired_OnlyWhileADispatchRuleExists()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(GatePassConfiguration.Default());
        var ready = model.GetFields.First(x => x.Key == "ReadyToWeigh");

        ready.IsRequired.Should().BeTrue("the default rules include a Dispatch flow");
        ready.RequirementText.Should().Be("Required");

        foreach (var dispatch in model.FlowRules.Where(x => x.Document == GatePassDocumentKind.Dispatch).ToList())
            model.RemoveRule(dispatch);

        ready.IsRequired.Should().BeFalse();
        ready.RequirementText.Should().Be("Optional");

        model.GetFields.Where(x => x.IsRequired).Select(x => x.Key)
            .Should().BeEquivalentTo("VehicleNumber", "GatePassNumber", "ErpFlow");
    }

    [Fact]
    public void Edited_IsRaisedByEdits_ButNotByLoad()
    {
        var model = new GatePassConfigEditorModel();
        var edits = 0;
        model.Edited += () => edits++;

        model.Load(Customised());
        edits.Should().Be(0);

        model.TimeoutSeconds = 30;
        var afterProperty = edits;
        afterProperty.Should().BeGreaterThan(0);

        model.Endpoints[1].Path = "/lookup2";
        model.AddRule().Flow = "x";
        edits.Should().BeGreaterThan(afterProperty);
    }

    [Fact]
    public void ResetMappingToDefaults_RestoresTheMapping_ButKeepsTimeoutAndRetry()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(Customised());
        var edited = false;
        model.Edited += () => edited = true;

        model.ResetMappingToDefaults();

        edited.Should().BeTrue();
        var config = model.ToConfiguration();
        config.TimeoutSeconds.Should().Be(45);
        config.Retry.MaxAttempts.Should().Be(7);
        config.Endpoints.Ping.Path.Should().Be(GatePassConfiguration.Default().Endpoints.Ping.Path);
        config.LookupVehicleParameter.Should().Be("vehicle_no");
        config.FlowRules.Should().HaveCount(GatePassConfiguration.DefaultFlowRules().Count);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("approved", 1)]
    [InlineData("approved, ready ;Approved", 2)]
    [InlineData(" a,, b ,\nc", 3)]
    public void AllowedStates_AreParsedDistinctAndTrimmed(string text, int expected)
    {
        GatePassConfigEditorModel.ParseAllowedStates(text).Should().HaveCount(expected);
    }

    [Fact]
    public void PostExamples_AreBuiltWithTheEngine_AndShowInvalidInsteadOfThrowing()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(GatePassConfiguration.Default());
        var at = new DateTime(2026, 11, 18, 9, 30, 0);

        var ok = model.BuildPostExamples(at);

        ok.CollectionGross.Should().Be("""{"gate_pass_no":"GP/2026/00123","gross_weight":9000.5,"weight_record_no":"REC/2026/00045"}""",
            "the example assumes the ERP already listed a record, which a Collection gross then names");
        ok.CollectionTare.Should().Be("""{"weight_record_no":"REC/2026/00045","tare_weight":4000}""");
        ok.DispatchGross.Should().Contain("gate_pass_no");
        ok.DispatchTare.Should().Contain("weighbridge_no");

        model.Collection.GrossWeightField = string.Empty;
        model.Dispatch.TareWeightField = "bad name";

        var broken = model.BuildPostExamples(at);
        broken.CollectionGross.Should().StartWith("invalid:");
        broken.CollectionTare.Should().Be(ok.CollectionTare, "only the gross side of Collection is broken");
        broken.DispatchGross.Should().Be(ok.DispatchGross);
        broken.DispatchTare.Should().StartWith("invalid:");
    }

    [Fact]
    public void OptionalProperties_AppearInTheExamples_WhenMapped()
    {
        var model = new GatePassConfigEditorModel();
        model.Load(GatePassConfiguration.Default());
        model.Collection.GrossRecordField = "record_ref";
        model.Collection.GrossTimestampField = "weighed_at";
        model.Collection.TareGatePassField = "gp";

        var examples = model.BuildPostExamples(new DateTime(2026, 11, 18, 9, 30, 0));

        examples.CollectionGross.Should().Contain("\"record_ref\":\"REC/2026/00045\"").And.Contain("\"weighed_at\":\"2026-11-18T09:30:00");
        examples.CollectionTare.Should().Contain("\"gp\":\"GP/2026/00123\"");
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// The Super Admin screen's view model, run against in-memory ports.
// ---------------------------------------------------------------------------------------------------------------------

public sealed class SuperAdminGatePassErpViewModelTests
{
    private const string SampleResponse = """
        {"data":{"plate":"WP CAB-1234","gate_pass_no":"GP/2026/00123","flow":"collection",
                 "driver_name":"A Driver","partner_name":"A Supplier","material_category":"Sand"}}
        """;

    [Fact]
    public async Task Load_ShowsTheStoredState_AndNeverTheKey()
    {
        var harness = new GpHarness(row: GpHarness.StoredRow(expiresOn: new DateTime(2026, 11, 25)));
        var vm = harness.ViewModel;

        await vm.LoadAsync();

        vm.IsLoaded.Should().BeTrue();
        vm.IsEnabled.Should().BeTrue();
        vm.BaseUrl.Should().Be("https://erp.example.com/api/v1");
        vm.HasApiKey.Should().BeTrue();
        vm.ApiKeyStatusText.Should().Be("A key is stored");
        vm.ConfigVersion.Should().Be(1);
        vm.ApiKeyExpiresOn.Should().Be(new DateTime(2026, 11, 25));
        vm.HasApiKeyExpiryWarning.Should().BeTrue();
        vm.ApiKeyExpiryWarning.Should().Contain("expires in 7 day");
        vm.IsDirty.Should().BeFalse();

        vm.BuildSaveRequest().NewApiKey.Should().BeNull("the stored key is never loaded into the screen");
        foreach (var property in typeof(SuperAdminGatePassErpViewModel).GetProperties().Where(x => x.PropertyType == typeof(string)))
            ((string?)property.GetValue(vm) ?? string.Empty).Should().NotContain("stored-secret", property.Name);
    }

    [Fact]
    public async Task Load_WithoutAKey_SaysNoKey()
    {
        var harness = new GpHarness();

        await harness.ViewModel.LoadAsync();

        harness.ViewModel.HasApiKey.Should().BeFalse();
        harness.ViewModel.ApiKeyStatusText.Should().Be("No key");
        harness.ViewModel.ConfigVersionText.Should().Be("Configuration not saved yet");
    }

    [Fact]
    public async Task Load_ByANonSuperAdmin_ShowsAClearMessage_AndBlocksSaving()
    {
        var harness = new GpHarness(roleId: AccessPolicy.AdminRoleId);
        var vm = harness.ViewModel;

        await vm.LoadAsync();

        vm.IsLoaded.Should().BeFalse();
        vm.MessageKind.Should().Be(SuperAdminGatePassErpViewModel.MessageError);
        vm.MessageText.Should().Contain("Only a Super Admin");
        vm.SaveCommand.CanExecute(null).Should().BeFalse();
        vm.TestConnectionCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Save_WithInvalidSettings_ShowsEveryErrorOnItsOwnLine_AndKeepsTheScreenAsItIs()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        vm.SetApiKey("typed-secret");
        vm.Editor.Collection.GrossWeightField = string.Empty;
        vm.Editor.GetFields.First(x => x.Key == "VehicleNumber").Path = string.Empty;

        vm.SaveCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        harness.Repository.Row.Should().BeNull("nothing may be stored when validation fails");
        vm.MessageKind.Should().Be(SuperAdminGatePassErpViewModel.MessageError);
        vm.MessageText.Should().Contain("Collection POST: gross weight field is required.");
        vm.MessageText.Should().Contain("GET mapping: Vehicle Number is required.");
        vm.MessageText.Split(Environment.NewLine).Should().HaveCountGreaterThan(2);
        vm.HasTypedApiKey.Should().BeTrue("a failed save must not throw away what the user typed");
        vm.Editor.Collection.GrossWeightField.Should().BeEmpty();
        vm.MessageText.Should().NotContain("typed-secret");
    }

    [Fact]
    public async Task Save_Succeeds_ShowsTheVersion_ClearsTheTypedKey_AndStoresItProtected()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        var cleared = 0;
        vm.TypedApiKeyCleared += () => cleared++;
        vm.IsEnabled = true;
        vm.BaseUrl = "  https://erp.example.com/api/v1  ";
        vm.SetApiKey("typed-secret");
        vm.IsDirty.Should().BeTrue();

        vm.SaveCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        vm.MessageKind.Should().Be(SuperAdminGatePassErpViewModel.MessageSuccess);
        vm.MessageText.Should().Be("Saved (configuration version 1)");
        vm.MessageText.Should().NotContain("typed-secret");
        harness.Repository.Row.Should().NotBeNull();
        harness.Repository.Row!.EncryptedApiKey.Should().Be("enc:typed-secret");
        harness.Repository.Row.BaseUrl.Should().Be("https://erp.example.com/api/v1");
        vm.HasTypedApiKey.Should().BeFalse();
        vm.HasApiKey.Should().BeTrue();
        vm.ApiKeyStatusText.Should().Be("A key is stored");
        vm.IsDirty.Should().BeFalse();
        cleared.Should().BeGreaterThan(0, "the PasswordBox must be emptied");

        // A second save with a changed mapping raises the version.
        vm.Editor.Endpoints[1].Path = "/lookup2";
        vm.SaveCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        vm.MessageText.Should().Be("Saved (configuration version 2)");
        harness.Repository.Row!.EncryptedApiKey.Should().Be("enc:typed-secret", "a blank key box keeps the stored key");
    }

    [Fact]
    public async Task Save_WithRemoveStoredKey_ClearsTheKey()
    {
        var harness = new GpHarness(row: GpHarness.StoredRow());
        var vm = harness.ViewModel;
        await vm.LoadAsync();
        vm.IsEnabled = false;
        vm.ClearApiKey = true;

        vm.ApiKeyStatusText.Should().Contain("removed");
        vm.SaveCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        harness.Repository.Row!.EncryptedApiKey.Should().BeNull();
        vm.HasApiKey.Should().BeFalse();
        vm.ClearApiKey.Should().BeFalse();
        vm.ApiKeyStatusText.Should().Be("No key");
    }

    [Fact]
    public async Task TypingAKey_DisablesRemoveStoredKey_AndRequestCarriesTheTypedKeyOnly()
    {
        var harness = new GpHarness(row: GpHarness.StoredRow());
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        vm.CanClearApiKey.Should().BeTrue();
        vm.ClearApiKey = true;
        vm.SetApiKey("new-key");

        vm.ClearApiKey.Should().BeFalse("a typed key replaces the stored one instead of removing it");
        vm.CanClearApiKey.Should().BeFalse();
        var request = vm.BuildSaveRequest();
        request.NewApiKey.Should().Be("new-key");
        request.ClearApiKey.Should().BeFalse();
    }

    [Fact]
    public async Task TestConnection_UsesTheValuesOnScreen_AndShowsTheOutcome()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();
        vm.BaseUrl = "https://erp.example.com/api/v1";
        vm.SetApiKey("typed-secret");
        vm.Editor.Endpoints[0].Path = "/health";

        vm.TestConnectionCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        var sent = harness.Api.Requests.Should().ContainSingle().Subject;
        sent.Url.Should().Be("https://erp.example.com/api/v1/health");
        sent.ApiKey.Should().Be("typed-secret");
        vm.TestResultState.Should().Be("Success");
        vm.TestResultText.Should().Contain("Succeeded").And.Contain("Connected").And.Contain("42 ms");
        vm.TestResultText.Should().NotContain("typed-secret");
        harness.Repository.Row.Should().BeNull("a test does not create settings");
    }

    [Fact]
    public async Task TestConnection_WithoutAKey_ReportsFailure()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();
        vm.BaseUrl = "https://erp.example.com/api/v1";

        vm.TestConnectionCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        harness.Api.Requests.Should().BeEmpty();
        vm.TestResultState.Should().Be("Failure");
        vm.TestResultText.Should().Contain("Enter the ERP API key");
    }

    [Fact]
    public async Task RunMappingTest_UsesTheUnsavedConfigurationOnScreen()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        vm.SampleJson = SampleResponse;
        vm.SampleVehicleNumber = "WP CAB-1234";

        // With the saved defaults the sample's "plate" is not found.
        vm.RunMappingTestCommand.Execute(null);
        await GpHarness.IdleAsync(vm);
        vm.PreviewFields.Single(x => x.Name == "Vehicle Number").Status.Should().Be("Missing");
        vm.PreviewProblems.Should().NotBeEmpty();

        // An edit that is NOT saved changes the next test.
        vm.Editor.GetFields.First(x => x.Key == "VehicleNumber").Path = "data.plate";
        vm.RunMappingTestCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        vm.HasPreviewResult.Should().BeTrue();
        var vehicle = vm.PreviewFields.Single(x => x.Name == "Vehicle Number");
        vehicle.Status.Should().Be("Found");
        vehicle.Value.Should().Be("WP CAB-1234");
        vehicle.RequiredText.Should().Be("Required");
        vm.PreviewFields.Single(x => x.Name == "State").Status.Should().Be("Not mapped");

        var candidate = vm.PreviewCandidates.Should().ContainSingle().Subject;
        candidate.IsUsable.Should().BeTrue();
        candidate.GatePassNumber.Should().Be("GP/2026/00123");
        candidate.Direction.Should().Be("IN");
        candidate.Document.Should().Be("Collection");
        candidate.Result.Should().Be("Usable");

        vm.PreviewProblems.Should().BeEmpty();
        vm.GrossPayloadPreview.Should().Contain("\"gate_pass_no\":\"GP/2026/00123\"");
        vm.TarePayloadPreview.Should().Contain("\"tare_weight\":4000");
        harness.Repository.Row.Should().BeNull("testing never saves");
    }

    [Fact]
    public async Task RunMappingTest_WithAnUnmappedFlow_ShowsTheBlockingReason()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();
        vm.Editor.GetFields.First(x => x.Key == "VehicleNumber").Path = "data.plate";
        vm.SampleJson = SampleResponse.Replace("\"collection\"", "\"internal_transfer\"");
        vm.SampleVehicleNumber = "WP CAB-1234";

        vm.RunMappingTestCommand.Execute(null);
        await GpHarness.IdleAsync(vm);

        var candidate = vm.PreviewCandidates.Should().ContainSingle().Subject;
        candidate.IsUsable.Should().BeFalse();
        candidate.Direction.Should().Be("not mapped");
        candidate.Result.Should().Contain("No IN/OUT mapping is configured for ERP flow 'internal_transfer'");
        vm.PreviewProblems.Should().Contain(x => x.Contains("No IN/OUT mapping"));
    }

    [Fact]
    public async Task RunMappingTest_WithoutASample_AsksForOne_AndWithBadJson_SaysSo()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        vm.RunMappingTestCommand.Execute(null);
        await GpHarness.IdleAsync(vm);
        vm.PreviewProblems.Should().Contain("Paste or load a sample GET response first.");

        vm.SampleJson = "{ not json";
        vm.RunMappingTestCommand.Execute(null);
        await GpHarness.IdleAsync(vm);
        vm.PreviewProblems.Should().Contain(x => x.StartsWith("The sample is not valid JSON"));
    }

    [Fact]
    public async Task Reload_DiscardsUnsavedEdits()
    {
        var harness = new GpHarness(row: GpHarness.StoredRow());
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        vm.Editor.TimeoutSeconds = 99;
        vm.BaseUrl = "https://elsewhere.example.com";
        vm.SetApiKey("half-typed");
        vm.IsDirty.Should().BeTrue();
        vm.DirtyText.Should().Be("Unsaved changes");

        await vm.LoadAsync();

        vm.Editor.TimeoutSeconds.Should().Be(20);
        vm.BaseUrl.Should().Be("https://erp.example.com/api/v1");
        vm.HasTypedApiKey.Should().BeFalse();
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task AddAndRemoveRuleCommands_EditTheRuleList()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();
        var before = vm.Editor.FlowRules.Count;

        vm.AddRuleCommand.Execute(null);
        vm.Editor.FlowRules.Should().HaveCount(before + 1);
        vm.IsDirty.Should().BeTrue();

        vm.RemoveRuleCommand.Execute(vm.Editor.FlowRules.Last());
        vm.Editor.FlowRules.Should().HaveCount(before);
    }

    [Fact]
    public async Task PostExamples_FollowTheEditsOnScreen()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.Editor.Collection.GrossWeightField = "weight_kg";

        vm.CollectionGrossExample.Should().Contain("\"weight_kg\":9000.5");
        changed.Should().Contain(nameof(SuperAdminGatePassErpViewModel.CollectionGrossExample));
    }

    [Fact]
    public async Task LoadSampleFromFile_ReadsTheFile_AndRejectsAMissingOne()
    {
        var harness = new GpHarness();
        var vm = harness.ViewModel;
        await vm.LoadAsync();

        var path = Path.Combine(Path.GetTempPath(), "gatepass-sample-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(path, SampleResponse);
            await vm.LoadSampleFromFileAsync(path);
            vm.SampleJson.Should().Be(SampleResponse);
        }
        finally
        {
            File.Delete(path);
        }

        await vm.LoadSampleFromFileAsync(path);
        vm.MessageKind.Should().Be(SuperAdminGatePassErpViewModel.MessageError);
        vm.MessageText.Should().Contain("not found");
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// The extended shared Sync Monitor.
// ---------------------------------------------------------------------------------------------------------------------

public sealed class ErpSyncMonitorGatePassTests
{
    private static ErpSyncQueueItemDto Item(long id, ErpSyncStatus status, ErpSyncOperationType operation, string? gatePass = null, int? version = null) => new()
    {
        Id = id,
        WeighTransactionId = id,
        TransactionNumber = "T-" + id,
        Status = status,
        AttemptCount = 1,
        MaxAttemptCount = 5,
        CreatedAtUtc = new DateTime(2026, 11, 18, 4, 0, 0, DateTimeKind.Utc),
        CompletedAtUtc = status == ErpSyncStatus.Succeeded ? new DateTime(2026, 11, 18, 5, 0, 0, DateTimeKind.Utc) : null,
        OperationType = operation,
        GatePassNumber = gatePass,
        ConfigVersion = version
    };

    private static (ErpSyncMonitorViewModel Vm, GpQueueService Queue) Create(int roleId = AccessPolicy.SuperAdminRoleId)
    {
        var queue = new GpQueueService();
        queue.Items.Add(Item(1, ErpSyncStatus.Succeeded, ErpSyncOperationType.CompletedWeighTransaction));
        queue.Items.Add(Item(2, ErpSyncStatus.NeedsReview, ErpSyncOperationType.GatePassGross, "GP/1", 3));
        queue.Items.Add(Item(3, ErpSyncStatus.Failed, ErpSyncOperationType.GatePassTare, "GP/1", 3));
        queue.Items.Add(Item(4, ErpSyncStatus.PermanentlyFailed, ErpSyncOperationType.GatePassGross, "GP/2", 2));
        queue.Items.Add(Item(5, ErpSyncStatus.Succeeded, ErpSyncOperationType.GatePassGross, "GP/3", 2));

        var vm = new ErpSyncMonitorViewModel(
            queue,
            new DialogService(),
            new FakeExceptionLogger(),
            new FakeUserContext(roleId),
            (ErpQueueAttentionMonitor)RuntimeHelpers.GetUninitializedObject(typeof(ErpQueueAttentionMonitor)),
            (GatePassJobAdminService)RuntimeHelpers.GetUninitializedObject(typeof(GatePassJobAdminService)));
        return (vm, queue);
    }

    [Fact]
    public Task Refresh_ShowsFriendlyStatuses_Operations_GatePassFields_AndChips() => WpfTestHost.RunAsync(async () =>
    {
        var (vm, _) = Create();

        await vm.InitializeAsync();

        vm.Items.Should().HaveCount(5);
        vm.Items.Select(x => x.StatusLabel).Should().Equal(
            "Synced", "Needs Review", "Pending/Retrying", "Failed", "Synced");
        vm.Items.Select(x => x.OperationText).Should().Equal("Legacy", "Gross", "Tare", "Gross", "Gross");
        vm.Items[1].GatePassText.Should().Be("GP/1");
        vm.Items[1].MappingVersionText.Should().Be("v3");
        vm.Items[0].MappingVersionText.Should().BeEmpty();

        vm.PendingRetryingChipText.Should().Be("Pending/Retrying 6");
        vm.NeedsReviewChipText.Should().Be("Needs Review 7");
        vm.FailedChipText.Should().Be("Failed 4");
        vm.SyncedChipText.Should().Be("Synced 6");
        vm.LastSyncText.Should().StartWith("Last synchronization: 2026-11-");
        vm.StatusOptions.Should().Contain("NeedsReview");
    });

    [Theory]
    [InlineData(ErpSyncStatus.Pending, "Pending/Retrying")]
    [InlineData(ErpSyncStatus.Processing, "Pending/Retrying")]
    [InlineData(ErpSyncStatus.Failed, "Pending/Retrying")]
    [InlineData(ErpSyncStatus.Succeeded, "Synced")]
    [InlineData(ErpSyncStatus.PermanentlyFailed, "Failed")]
    [InlineData(ErpSyncStatus.NeedsReview, "Needs Review")]
    public void StatusLabels_AreFriendly(ErpSyncStatus status, string label)
    {
        ErpSyncQueueItemRow.LabelFor(status).Should().Be(label);
    }

    [Fact]
    public Task GatePassActions_AreShownOnlyToSuperAdmins_AndOnlyForGatePassItems() => WpfTestHost.RunAsync(async () =>
    {
        var (vm, _) = Create();
        await vm.InitializeAsync();

        vm.SelectedItem = vm.Items.Single(x => x.Id == 1);
        vm.ShowGatePassActions.Should().BeFalse("legacy items have no Gate Pass actions");
        vm.CanConfirmSelected.Should().BeFalse();

        vm.SelectedItem = vm.Items.Single(x => x.Id == 2);
        vm.ShowGatePassActions.Should().BeTrue();
        vm.CanConfirmSelected.Should().BeTrue();
        vm.CanRebuildSelected.Should().BeTrue();
        vm.CanRegenerateSelected.Should().BeFalse("Gate Pass items are rebuilt, not regenerated from a legacy profile");
        vm.ConfirmRecordCommand.CanExecute(null).Should().BeTrue();
        vm.RebuildCommand.CanExecute(null).Should().BeTrue();

        vm.SelectedItem = vm.Items.Single(x => x.Id == 5);
        vm.ShowGatePassActions.Should().BeTrue();
        vm.CanConfirmSelected.Should().BeFalse("a synced item cannot be confirmed again");
        vm.CanRebuildSelected.Should().BeFalse("a synced item cannot be rebuilt");
    });

    [Fact]
    public Task GatePassActions_AreHiddenFromAdmins() => WpfTestHost.RunAsync(async () =>
    {
        var (vm, _) = Create(roleId: AccessPolicy.AdminRoleId);
        await vm.InitializeAsync();

        vm.SelectedItem = vm.Items.Single(x => x.Id == 2);

        vm.ShowGatePassActions.Should().BeFalse();
        vm.ConfirmRecordCommand.CanExecute(null).Should().BeFalse();
        vm.RebuildCommand.CanExecute(null).Should().BeFalse();
    });
}

// ---------------------------------------------------------------------------------------------------------------------
// The XAML itself: it must load against the real theme, with every binding resolving.
// ---------------------------------------------------------------------------------------------------------------------

public sealed class SuperAdminGatePassErpViewSmokeTests
{
    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages { get; } = new();

        public override void Write(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
                lock (Messages)
                    Messages.Add(message);
        }

        public override void WriteLine(string? message) => Write(message);
    }

    private static void Layout(FrameworkElement element, double width = 1250, double height = 820)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static ErpSyncMonitorView MonitorView()
    {
        var queue = new GpQueueService();
        queue.Items.Add(new ErpSyncQueueItemDto
        {
            Id = 1, TransactionNumber = "T-1", Status = ErpSyncStatus.NeedsReview,
            OperationType = ErpSyncOperationType.GatePassGross, GatePassNumber = "GP/1", ConfigVersion = 2,
            CreatedAtUtc = DateTime.UtcNow
        });

        var viewModel = new ErpSyncMonitorViewModel(
            queue, new DialogService(), new FakeExceptionLogger(), new FakeUserContext(),
            (ErpQueueAttentionMonitor)RuntimeHelpers.GetUninitializedObject(typeof(ErpQueueAttentionMonitor)),
            (GatePassJobAdminService)RuntimeHelpers.GetUninitializedObject(typeof(GatePassJobAdminService)));
        return new ErpSyncMonitorView(viewModel);
    }

    [Fact]
    public Task ViewLoads_WithAllSevenTabs_AndEveryBindingResolves() => WpfTestHost.RunAsync(async () =>
    {
        var listener = new BindingErrors();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

        try
        {
            var harness = new GpHarness(row: GpHarness.StoredRow(expiresOn: new DateTime(2026, 11, 25)));
            await harness.ViewModel.LoadAsync();
            harness.ViewModel.SampleJson = """{"data":{"vehicle_no":"WP CAB-1234","gate_pass_no":"GP/1","flow":"collection"}}""";
            harness.ViewModel.RunMappingTestCommand.Execute(null);
            await GpHarness.IdleAsync(harness.ViewModel);

            var view = new SuperAdminGatePassErpView(harness.ViewModel, MonitorView);
            Layout(view);

            var tabs = (TabControl)view.FindName("MainTabs");
            tabs.Items.Cast<TabItem>().Select(x => x.Header?.ToString()).Should().Equal(
                "Connection", "Endpoints", "GET Mapping", "POST Mapping",
                "IN/OUT", "Test Mapping", "Sync Monitor");

            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                Layout(view);
                await WpfTestHost.DrainAsync();
                Layout(view);
                WpfTestHost.SnapshotIfRequested(view, "gatepass-tab-" + i, 1250, 820);
            }

            var host = (ContentControl)view.FindName("MonitorHost");
            host.Content.Should().BeOfType<ErpSyncMonitorView>("the Sync Monitor tab embeds the shared monitor");

            tabs.SelectedIndex = 0;
            Layout(view);
            host.Content.Should().BeNull("the monitor is released when its tab is left");

            // The key box is never bound: typing into it only reaches the private field.
            var box = (PasswordBox)view.FindName("ApiKeyPasswordBox");
            box.Password = "typed-secret";
            harness.ViewModel.HasTypedApiKey.Should().BeTrue();
            harness.ViewModel.BuildSaveRequest().NewApiKey.Should().Be("typed-secret");
            harness.ViewModel.ApiKeyStatusText.Should().NotContain("typed-secret");

            // The shared monitor's empty-state border has always bound Items.Count to Visibility (its style overrides the value):
            // that older warning is not part of this screen.
            listener.Messages
                .Where(x => x.Contains("BindingExpression") || x.Contains("Cannot find") || x.Contains("StaticResource"))
                .Where(x => !x.Contains("Path=Items.Count"))
                .Should().BeEmpty("every binding must resolve against the real view models");
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
        }
    });

    [Fact]
    public Task MonitorView_ShowsGatePassColumnsAndTheSuperAdminButtons() => WpfTestHost.RunAsync(async () =>
    {
        var view = MonitorView();
        var viewModel = (ErpSyncMonitorViewModel)view.DataContext;
        await viewModel.InitializeAsync();
        viewModel.SelectedItem = viewModel.Items.Single();
        Layout(view, 1250, 800);

        var grid = FindFirst<DataGrid>(view)!;
        grid.Columns.Select(x => x.Header?.ToString()).Should().Contain(new[] { "Operation", "Gate Pass", "ERP Record", "Mapping" });

        var buttons = AllOf<Button>(view).Select(x => x.Content?.ToString()).ToList();
        buttons.Should().Contain("Confirm record…").And.Contain("Rebuild with current mapping");

        view.ShowTitle = false;
        view.ShowTitle.Should().BeFalse();
    });

    private static T? FindFirst<T>(DependencyObject root) where T : DependencyObject => AllOf<T>(root).FirstOrDefault();

    private static IEnumerable<T> AllOf<T>(DependencyObject root) where T : DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;

            foreach (var nested in AllOf<T>(child))
                yield return nested;
        }
    }
}
