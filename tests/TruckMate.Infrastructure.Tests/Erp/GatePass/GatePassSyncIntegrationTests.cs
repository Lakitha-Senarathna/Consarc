using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Tests.Persistence.LocalDb;

namespace TruckMate.Infrastructure.Tests.Erp.GatePass;

/// <summary>
/// The Gate Pass lookup, the gross / tare outbox and the worker against a real (disposable) LocalDB database, the real HTTP
/// client and a local mock ERP. No real ERP, no real database and no real application instance is involved.
/// </summary>
[Collection(DisposableLocalDbCollection.Name)]
[SupportedOSPlatform("windows")]
public sealed class GatePassSyncIntegrationTests
{
    private const string Vehicle = "WP CA-1234";
    private readonly DisposableLocalDbFixture _localDb;

    public GatePassSyncIntegrationTests(DisposableLocalDbFixture localDb)
    {
        _localDb = localDb;
    }

    private static FakeOdooErp.GatePassRow Collection(string vehicle = Vehicle, string gatePass = "GP/2026/00012") =>
        new() { Vehicle = vehicle, GatePass = gatePass };

    private static FakeOdooErp.GatePassRow Dispatch(string vehicle = Vehicle, string gatePass = "GP/2026/00046") =>
        new() { Vehicle = vehicle, GatePass = gatePass, Flow = "dispatch", OperationCode = "outgoing", Partner = "Customer One", Material = "Pepper" };

    // ---------------------------------------------------------------- settings

    [Fact]
    public async Task Settings_AreValidatedBeforeSaving_VersionedAndTheApiKeyIsProtected()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        env.LoginAs(roleId: 1);
        await using var scope = env.Provider.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();

        var invalid = GatePassConfiguration.Default();
        invalid.Collection.TareRecordField = string.Empty;
        var rejected = await settings.SaveAsync(new GatePassSettingsSaveRequest
        {
            IsEnabled = true, BaseUrl = env.Server.BaseUrl, NewApiKey = "k", Configuration = invalid
        });
        rejected.IsSuccess.Should().BeFalse();
        rejected.Error.Should().Contain("tare ERP record field");
        (await settings.GetForEditAsync()).Value!.Version.Should().Be(0, "nothing was saved");

        var saved = await settings.SaveAsync(new GatePassSettingsSaveRequest
        {
            IsEnabled = true, BaseUrl = env.Server.BaseUrl, NewApiKey = "super-secret-key", Configuration = GatePassConfiguration.Default()
        });
        saved.IsSuccess.Should().BeTrue(saved.Error);

        var edit = (await settings.GetForEditAsync()).Value!;
        edit.Version.Should().Be(1);
        edit.HasApiKey.Should().BeTrue();

        var changed = GatePassConfiguration.Default();
        changed.Collection.TareWeightField = "tare_kg";
        (await settings.SaveAsync(new GatePassSettingsSaveRequest
        {
            IsEnabled = true, BaseUrl = env.Server.BaseUrl, Configuration = changed
        })).IsSuccess.Should().BeTrue();
        (await settings.GetForEditAsync()).Value!.Version.Should().Be(2, "a changed mapping is a new version");

        await using var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        var row = await context.ErpGatePassSettings.AsNoTracking().SingleAsync();
        row.EncryptedApiKey.Should().NotBeNullOrEmpty().And.NotContain("super-secret-key", "the key is stored with Windows data protection");
        row.ConfigJson.Should().NotContain("super-secret-key");
        (await context.AuditTrails.AsNoTracking().Where(x => x.ActionType == "ERP_GATEPASS_SETTINGS_SAVED").ToListAsync())
            .Should().HaveCount(2).And.OnlyContain(x => !x.Description.Contains("super-secret-key"));
    }

    [Fact]
    public async Task StartupUpgrade_MovesAnOldSavedConfiguration_Once_KeepsTheCustomersValues_AndTheKeyAndJobsAreUntouched()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c => { c.TimeoutSeconds = 45; c.Retry.MaxAttempts = 7; });
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00040", Vehicle, "GP/2026/00012");   // a queued job from "before"
        var jobBefore = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);

        // Rewrite the stored document the way an earlier build saved it: no schema version, old dispatch list path, no record fields.
        string encryptedKeyBefore;
        await using (var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync())
        {
            var row = await context.ErpGatePassSettings.SingleAsync();
            encryptedKeyBefore = row.EncryptedApiKey!;
            var node = global::System.Text.Json.Nodes.JsonNode.Parse(row.ConfigJson)!.AsObject();
            node.Remove(nameof(GatePassConfiguration.SchemaVersion));
            node["Get"]!["RecordsPath"] = "data.records";
            node["Collection"]!["GrossRecordField"] = string.Empty;
            node["Dispatch"]!["GrossRecordField"] = string.Empty;
            node["Responses"]!["InvalidStateCodes"] = new global::System.Text.Json.Nodes.JsonArray("invalid_state");
            row.Update(row.IsEnabled, row.BaseUrl, row.ApiKeyExpiresOn, node.ToJsonString(), "older-build", DateTime.UtcNow);
            await context.SaveChangesAsync();
        }

        int versionBefore;
        await using (var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync())
            versionBefore = (await context.ErpGatePassSettings.AsNoTracking().SingleAsync()).Version;

        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();
            var notes = await settings.UpgradeStoredConfigurationAsync();
            notes.Should().NotBeEmpty();

            // The second start finds nothing to do.
            (await settings.UpgradeStoredConfigurationAsync()).Should().BeEmpty();
        }

        await using (var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync())
        {
            var row = await context.ErpGatePassSettings.AsNoTracking().SingleAsync();
            row.Version.Should().Be(versionBefore + 1, "one configuration version for the upgrade, none for the second start");
            row.EncryptedApiKey.Should().Be(encryptedKeyBefore, "the protected API key is never touched");
            row.IsEnabled.Should().BeTrue();

            var upgraded = GatePassConfiguration.FromJson(row.ConfigJson, out var again);
            again.Should().BeEmpty("the stored document now carries its schema version");
            upgraded.SchemaVersion.Should().Be(GatePassConfiguration.CurrentSchemaVersion);
            upgraded.Get.RecordsPath.Should().Be("data.weighbridge_records");
            upgraded.Collection.GrossRecordField.Should().Be("weight_record_no");
            upgraded.Dispatch.GrossRecordField.Should().Be("weighbridge_no");
            upgraded.TimeoutSeconds.Should().Be(45, "the customer's own settings survive");
            upgraded.Retry.MaxAttempts.Should().Be(7);
            GatePassConfigurationValidator.Validate(upgraded).Should().BeEmpty();

            (await context.AuditTrails.AsNoTracking().Where(x => x.ActionType == "ERP_GATEPASS_CONFIG_UPGRADED").ToListAsync())
                .Should().ContainSingle().Which.Description.Should().NotContain(env.Erp.ApiKey);
        }

        var jobAfter = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        jobAfter.PayloadSnapshot.Should().Be(jobBefore.PayloadSnapshot, "an already queued job keeps the body it was built with");
        jobAfter.Status.Should().Be(jobBefore.Status);

        env.Erp.Records.Should().BeEmpty("the upgrade sends nothing to the ERP");
        env.Server.Posts.Should().BeEmpty();
    }

    [Fact]
    public async Task StartupUpgrade_LeavesAnUnreadableDocumentAsItIs_AndNeverReplacesItWithDefaults()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        await using (var context = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync())
        {
            var row = await context.ErpGatePassSettings.SingleAsync();
            row.Update(row.IsEnabled, row.BaseUrl, row.ApiKeyExpiresOn, "{ this is not json", "test", DateTime.UtcNow);
            await context.SaveChangesAsync();
        }

        await using (var scope = env.Provider.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<GatePassSettingsService>().UpgradeStoredConfigurationAsync()).Should().BeEmpty();

        await using var check = await env.Provider.GetRequiredService<IDbContextFactory<TruckMateDbContext>>().CreateDbContextAsync();
        (await check.ErpGatePassSettings.AsNoTracking().SingleAsync()).ConfigJson.Should().Be("{ this is not json");
    }

    [Fact]
    public async Task Settings_CanOnlyBeChangedBySuperAdmin()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        env.LoginAs(roleId: 2);   // Admin
        await using var scope = env.Provider.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();

        var result = await settings.SaveAsync(new GatePassSettingsSaveRequest
        {
            IsEnabled = true, BaseUrl = env.Server.BaseUrl, NewApiKey = "k", Configuration = GatePassConfiguration.Default()
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Super Admin");
        (await settings.GetForEditAsync()).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task TestConnection_ReportsSuccessAndWrongKey()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.LoginAs(roleId: 1);
        await using var scope = env.Provider.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();

        var ok = await settings.TestConnectionAsync(env.Server.BaseUrl, null, GatePassConfiguration.Default());
        ok.Value!.Succeeded.Should().BeTrue(ok.Value.Message);

        var wrong = await settings.TestConnectionAsync(env.Server.BaseUrl, "wrong-key", GatePassConfiguration.Default());
        wrong.Value!.Succeeded.Should().BeFalse();
        wrong.Value.Message.Should().Contain("rejected the API key");

        env.Server.GoOffline();
        var offline = await settings.TestConnectionAsync(env.Server.BaseUrl, null, GatePassConfiguration.Default());
        offline.Value!.Succeeded.Should().BeFalse();
        offline.Value.Message.Should().Contain("could not be reached");

        var stored = (await settings.GetForEditAsync()).Value!;
        stored.LastTestSucceeded.Should().BeFalse("the last result is stored for the dashboard");
    }

    // ---------------------------------------------------------------- lookup against the real HTTP client

    [Fact]
    public async Task Lookup_UsesTheBearerKey_AndVerifiesCollectionAndDispatchGatePasses()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection("WP CA-1234", "GP/2026/00012"));
        env.Erp.GatePasses.Add(Dispatch("WP LB-5555", "GP/2026/00046"));
        await using var scope = env.Provider.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<GatePassLookupService>();

        var collection = await lookup.LookupAsync("WP CA-1234");
        var dispatch = await lookup.LookupAsync("WP LB-5555");
        var missing = await lookup.LookupAsync("NOPE-1");

        collection.IsVerified.Should().BeTrue(collection.Message);
        collection.Verification!.Direction.Should().Be(DirectionType.GR);
        dispatch.IsVerified.Should().BeTrue(dispatch.Message);
        dispatch.Verification!.Direction.Should().Be(DirectionType.GD);
        dispatch.Verification.DocumentKind.Should().Be(GatePassDocumentKind.Dispatch);
        missing.Status.Should().Be(GatePassLookupStatus.NotFound);
        env.Server.Requests.Should().OnlyContain(x => x.Authorization == "Bearer " + env.Erp.ApiKey);
    }

    [Fact]
    public async Task Lookup_WhenTheErpIsOffline_BlocksWithAClearError()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Server.GoOffline();
        await using var scope = env.Provider.CreateAsyncScope();

        var outcome = await scope.ServiceProvider.GetRequiredService<GatePassLookupService>().LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Unavailable);
        outcome.Message.Should().Contain("cannot be reached");
    }

    // ---------------------------------------------------------------- gross / tare sequencing

    [Fact]
    public async Task GrossIsSentFirst_ThenTareToTheSameErpRecord_AndTheRecordIsStored()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00001", Vehicle, "GP/2026/00012", gross: 9000.5m);
        await env.CompleteSecondWeightAsync(transaction.Id, 4000m);   // second weight completes before the gross has been sent

        var tareBefore = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare);
        GatePassJobPayloads.IsWaitingForGross(tareBefore.PayloadSnapshot).Should().BeTrue();

        var kinds = await env.RunWorkerUntilIdleAsync();

        kinds.Should().Equal(GatePassAttemptKind.Delivered, GatePassAttemptKind.Delivered);
        var posts = env.Server.Posts.ToList();
        posts.Select(x => x.Path).Should().Equal(
            "/api/weighbridge/v1/weight/gross", "/api/weighbridge/v1/weight/tare");
        posts[0].Body.Should().Be("""{"gate_pass_no":"GP/2026/00012","gross_weight":9000.5}""");
        posts[1].Body.Should().Be("""{"weight_record_no":"WR/2026/00031","tare_weight":4000}""");
        posts.Should().OnlyContain(x => x.Authorization == "Bearer " + env.Erp.ApiKey && !string.IsNullOrEmpty(x.IdempotencyKey));

        var gross = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        var tare = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare);
        gross.Status.Should().Be(ErpSyncStatus.Succeeded);
        gross.ExternalRecordId.Should().Be("WR/2026/00031");
        tare.Status.Should().Be(ErpSyncStatus.Succeeded);
        (await env.TransactionAsync(transaction.Id)).ErpRecordNumber.Should().Be("WR/2026/00031");
        env.Erp.Records["WR/2026/00031"].Gross.Should().Be(9000.5m);
        env.Erp.Records["WR/2026/00031"].Tare.Should().Be(4000m);
        env.Erp.Records.Should().HaveCount(1, "the tare never creates a second ERP record");
    }

    [Fact]
    public async Task DispatchGrossAndTare_UseTheDispatchEndpointsAndWeighbridgeNumber()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00002", Vehicle, "GP/2026/00046", gross: 12700.5m, kind: GatePassDocumentKind.Dispatch);
        await env.CompleteSecondWeightAsync(transaction.Id, 12000m);

        await env.RunWorkerUntilIdleAsync();

        var posts = env.Server.Posts.ToList();
        posts.Select(x => x.Path).Should().Equal(
            "/api/weighbridge/v1/dispatch/weight/gross", "/api/weighbridge/v1/dispatch/weight/tare");
        posts[0].Body.Should().Be("""{"gate_pass_no":"GP/2026/00046","gross_weight":12700.5}""");
        posts[1].Body.Should().Be("""{"weighbridge_no":"WB/2026/00031","tare_weight":12000}""");
        (await env.TransactionAsync(transaction.Id)).ErpRecordNumber.Should().Be("WB/2026/00031");
    }

    [Fact]
    public async Task GrossAndTareSequencing_SurvivesARestartBetweenThem()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00003", Vehicle, "GP/2026/00012");
        await env.CompleteSecondWeightAsync(transaction.Id, 4000m);

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);   // gross only
        env.Server.Posts.Should().ContainSingle();

        env.Restart();   // application closed and started again
        env.LoginAs(4);

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);   // the pending tare
        env.Server.Posts.Select(x => x.Path).Should().Equal(
            "/api/weighbridge/v1/weight/gross", "/api/weighbridge/v1/weight/tare");
        env.Erp.Records.Values.Single().Tare.Should().Be(4000m);
        (await env.RunWorkerOnceAsync()).Should().BeNull("nothing is left");
    }

    [Fact]
    public async Task PendingJobs_SurviveARestart_AndAreStillSentOnce()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        env.Server.GoOffline();
        var transaction = await env.CreateFirstWeightAsync("26-00004", Vehicle, "GP/2026/00012");
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);

        env.Restart();
        env.LoginAs(4);
        env.Server.GoOnline();
        env.Clock.Advance(TimeSpan.FromMinutes(5));

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);
        env.Erp.PostsAccepted.Should().Be(1);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
    }

    [Fact]
    public async Task TareIsNeverSent_WhileTheGrossNeedsReview()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.ForcedPostErrorStatus = 409;
        env.Erp.ForcedPostErrorBody = """{"success":false,"error":{"code":"invalid_state","message":"Gate pass already weighed"}}""";
        var transaction = await env.CreateFirstWeightAsync("26-00005", Vehicle, "GP/2026/00012");
        await env.CompleteSecondWeightAsync(transaction.Id, 4000m);

        var kinds = await env.RunWorkerUntilIdleAsync();

        kinds.Should().Equal(GatePassAttemptKind.NeedsReview);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.NeedsReview);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare)).Status.Should().Be(ErpSyncStatus.Pending);
        env.Server.Posts.Should().ContainSingle("the tare must not be sent until the gross is Synced");

        // local transaction is untouched by the ERP trouble
        var local = await env.TransactionAsync(transaction.Id);
        local.Status.Should().Be(TransactionStatus.Completed);
        local.FirstWeight.Should().Be(9000m);
        local.SecondWeight.Should().Be(4000m);
        local.NetWeight.Should().Be(5000m);
    }

    // ---------------------------------------------------------------- retries

    [Fact]
    public async Task ErpOffline_RetriesWithBackoff_ThenDeliversOnceItIsBackOnline()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();   // a Collection retry always asks the ERP first (see the reconcile tests)
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00006", Vehicle, "GP/2026/00012");
        env.Server.GoOffline();

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);
        var failed = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        failed.Status.Should().Be(ErpSyncStatus.Failed);
        failed.NextAttemptAtUtc.Should().BeCloseTo(env.Clock.Now.AddSeconds(30), TimeSpan.FromSeconds(2));
        failed.LastErrorMessage.Should().Contain("not reachable");

        (await env.RunWorkerOnceAsync()).Should().BeNull("the retry is not due yet");

        env.Server.GoOnline();
        env.Clock.Advance(TimeSpan.FromSeconds(31));
        // The previous failure was unconfirmed, so the ERP is asked first whether the weight already arrived (it did not).
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        env.Erp.PostsAccepted.Should().Be(1);
        env.Server.Requests.Count(x => x.Path.EndsWith("/lookup")).Should().Be(1, "one reconciliation lookup before the resend");
    }

    [Fact]
    public async Task Http409Busy_IsRetriedAfterAShortControlledDelay()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.BusyResponses = 2;
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00007", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.RetryBusy);
        var first = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        first.NextAttemptAtUtc.Should().BeCloseTo(env.Clock.Now.AddSeconds(5), TimeSpan.FromSeconds(2));

        env.Clock.Advance(TimeSpan.FromSeconds(6));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.RetryBusy);
        var second = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        second.NextAttemptAtUtc.Should().BeCloseTo(env.Clock.Now.AddSeconds(10), TimeSpan.FromSeconds(2), "the busy backoff doubles");

        env.Clock.Advance(TimeSpan.FromSeconds(11));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);
        env.Erp.PostsAccepted.Should().Be(1, "busy answers created no record");
    }

    [Fact]
    public async Task ServerErrors_AreRetried_AndNeverCreateTwoRecords()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.ServerErrors = 2;
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00008", Vehicle, "GP/2026/00012");

        for (var i = 0; i < 6; i++)
        {
            env.Clock.Advance(TimeSpan.FromMinutes(40));
            await env.RunWorkerOnceAsync();
        }

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        env.Erp.Records.Should().HaveCount(1);
        env.Erp.PostsAccepted.Should().Be(1);
    }

    [Fact]
    public async Task CorrelationReference_IsTheSameOnEveryAttempt_ButNothingRelies_OnTheUndocumentedHeader()
    {
        // The guide does not document Idempotency-Key. The header is still sent as a correlation id (harmless when ignored),
        // but duplicate protection comes from the reconcile-before-resend rule, never from the header.
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        env.Erp.ServerErrors = 1;
        var transaction = await env.CreateFirstWeightAsync("26-00010", Vehicle, "GP/2026/00012");

        await env.RunWorkerOnceAsync();
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        await env.RunWorkerOnceAsync();

        var keys = env.Server.Posts.Select(x => x.IdempotencyKey).ToList();
        keys.Should().HaveCount(2);
        keys.Distinct().Should().ContainSingle("a retry carries the same correlation id");
        keys[0].Should().Contain("26-00010");
        env.Erp.Records.Should().HaveCount(1);
        env.Erp.LookupQueries.Should().ContainSingle("the retry asked the ERP what it holds before sending again");
    }

    // ---------------------------------------------------------------- the guide's idempotency and record rules

    [Fact]
    public async Task Collection_LostAnswer_IsNeverResentBlindly_GoesToNeedsReview_WithOneErpRecord()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c => c.TimeoutSeconds = 5);
        env.Erp.GatePasses.Add(Collection());
        env.Erp.SlowNextGross = TimeSpan.FromSeconds(8);   // the ERP stores the gross but the answer is too late
        var transaction = await env.CreateFirstWeightAsync("26-00030", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry, "the answer never arrived");
        env.Erp.Records.Should().HaveCount(1, "the ERP did record the gross");

        env.Clock.Advance(TimeSpan.FromMinutes(1));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.NeedsReview);

        env.Server.Posts.Should().ContainSingle("the weight was NOT sent a second time");
        env.Erp.Records.Should().HaveCount(1, "no second weight record was created");
        env.Erp.PostsAccepted.Should().Be(1);
        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.NeedsReview);
        job.PayloadSnapshot.Should().Contain("9000", "the local job and its weight are preserved");
        job.LastErrorMessage.Should().Contain("NOT sent again").And.Contain(env.Erp.Records.Keys.Single());

        // The local weighing is untouched and still routes to the second weight.
        (await env.TransactionAsync(transaction.Id)).Status.Should().Be(TransactionStatus.Pending);

        // A Super Admin confirms the record the ERP already holds: the item becomes Synced without sending anything.
        env.LoginAs(roleId: 1);
        await using var scope = env.Provider.CreateAsyncScope();
        var confirm = await scope.ServiceProvider.GetRequiredService<GatePassJobAdminService>()
            .ConfirmDeliveredAsync(job.Id, env.Erp.Records.Keys.Single());
        confirm.IsSuccess.Should().BeTrue(confirm.Error);

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        (await env.TransactionAsync(transaction.Id)).ErpRecordNumber.Should().Be(env.Erp.Records.Keys.Single());
        env.Server.Posts.Should().ContainSingle();
    }

    [Fact]
    public async Task TheMockErp_ModelsTheGuide_ARepeatedGatePassOnlyCollectionGross_CreatesASecondRecord()
    {
        // Documents WHY the repeat is guarded: the guide only reuses an untouched draft, so two gate-pass-only gross POSTs
        // create two weight records at the ERP.
        using var server = MockErpServer.Start();
        var erp = new FakeOdooErp();
        erp.GatePasses.Add(Collection());
        server.Handler = erp.Handle;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("Authorization", "Bearer " + erp.ApiKey);

        for (var i = 0; i < 2; i++)
        {
            using var body = new StringContent("""{"gate_pass_no":"GP/2026/00012","gross_weight":9000}""", global::System.Text.Encoding.UTF8, "application/json");
            (await http.PostAsync(server.BaseUrl + "/weight/gross", body)).EnsureSuccessStatusCode();
        }

        erp.Records.Should().HaveCount(2);
    }

    [Fact]
    public async Task Collection_ARecordTheErpAlreadyHeldAtLookup_IsTargetedByEveryAttempt_SoARepeatCannotDuplicate()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c => c.TimeoutSeconds = 5);
        var row = Collection();
        row.OpenRecords.Add(("WR/2026/00020", "draft"));   // an untouched draft the ERP created for the pass
        env.Erp.GatePasses.Add(row);
        env.Erp.SlowNextGross = TimeSpan.FromSeconds(8);
        var transaction = await env.CreateFirstWeightAsync("26-00035", Vehicle, "GP/2026/00012", erpRecordNumber: "WR/2026/00020");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);

        env.Erp.Records.Keys.Should().Equal("WR/2026/00020");
        var posts = env.Server.Posts.ToList();
        posts.Should().HaveCount(2);
        posts.Should().OnlyContain(x => x.Body.Contains("\"weight_record_no\":\"WR/2026/00020\""), "both attempts name the same record");
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).ExternalRecordId.Should().Be("WR/2026/00020");
    }

    [Fact]
    public async Task Collection_WhenTheErpCannotAnswerTheReconcileCheck_NothingIsPosted_UntilItCan()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c => c.TimeoutSeconds = 5);
        env.Erp.GatePasses.Add(Collection());
        env.Erp.ServerErrors = 1;   // the first POST answers 503: it is unknown whether the ERP stored it
        var transaction = await env.CreateFirstWeightAsync("26-00036", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);
        env.Server.Posts.Should().ContainSingle();

        env.Server.GoOffline();   // the check cannot be answered now
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);
        env.Server.Posts.Should().ContainSingle("no weight is sent while the ERP cannot say what it holds");
        var waiting = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        waiting.Status.Should().Be(ErpSyncStatus.Failed, "the local job is kept and retried");

        env.Server.GoOnline();
        env.Clock.Advance(TimeSpan.FromMinutes(40));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);
        env.Erp.Records.Should().HaveCount(1);
    }

    [Fact]
    public async Task Collection_ARetryAfterAFailedAttempt_AsksTheErpFirst_AndIsRefusedWhenAnotherRecordAppeared()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Collection());
        env.Erp.ForcedPostErrorStatus = 500;
        env.Erp.ForcedPostErrorBody = "{}";
        var transaction = await env.CreateFirstWeightAsync("26-00037", Vehicle, "GP/2026/00012");
        await env.RunWorkerOnceAsync();                       // the ERP failed; unknown whether it stored anything
        env.Erp.ForcedPostErrorStatus = 0;
        env.Erp.Records["WR/2026/00099"] = new FakeOdooErp.RecordRow { Number = "WR/2026/00099", GatePass = "GP/2026/00012", Gross = 9000m, State = "gross_done" };

        env.Clock.Advance(TimeSpan.FromHours(1));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.NeedsReview);

        env.Server.Posts.Should().ContainSingle("only the first, failed attempt was ever sent");
        env.Erp.Records.Should().HaveCount(1);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.NeedsReview);
    }

    [Fact]
    public async Task Collection_WhenTheErpNoLongerListsThePass_TheRetryGoesToNeedsReview_WithoutPosting()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c => c.TimeoutSeconds = 5);
        env.Erp.GatePasses.Add(Collection());
        env.Erp.ServerErrors = 1;
        var transaction = await env.CreateFirstWeightAsync("26-00038", Vehicle, "GP/2026/00012");
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);

        env.Erp.GatePasses.Clear();   // the pass is closed or gone: lookup answers 404
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.NeedsReview);

        env.Server.Posts.Should().ContainSingle();
        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.NeedsReview);
        job.LastErrorMessage.Should().Contain("Check the Gate Pass in the ERP");
    }

    [Fact]
    public async Task DispatchRepeatedGross_IsAnIdempotentSuccess_OnTheSameRecord()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(c => c.TimeoutSeconds = 5);
        env.Erp.GatePasses.Add(Dispatch());
        env.Erp.SlowNextGross = TimeSpan.FromSeconds(8);
        var transaction = await env.CreateFirstWeightAsync(
            "26-00031", Vehicle, "GP/2026/00046", gross: 12700.5m, kind: GatePassDocumentKind.Dispatch);

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Retry);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);

        env.Erp.Records.Should().HaveCount(1);
        env.Erp.PostsAccepted.Should().Be(1, "the replay was answered idempotent:true and stored nothing new");
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).ExternalRecordId.Should().StartWith("WB/2026/");
    }

    [Fact]
    public async Task ARecordChosenFromSeveralOpenOnes_IsSentWithTheGross_AndTheTareGoesToTheSameRecord()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var row = Dispatch();
        row.OpenRecords.Add(("WB/2026/00027", "draft"));
        row.OpenRecords.Add(("WB/2026/00028", "draft"));
        env.Erp.GatePasses.Add(row);

        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<GatePassLookupService>().LookupAsync(Vehicle);
            outcome.Status.Should().Be(GatePassLookupStatus.NeedsSelection);
            outcome.Candidates.Select(x => x.ErpRecordNumber).Should().Equal("WB/2026/00027", "WB/2026/00028");
        }

        var transaction = await env.CreateFirstWeightAsync(
            "26-00032", Vehicle, "GP/2026/00046", gross: 12700.5m, kind: GatePassDocumentKind.Dispatch, erpRecordNumber: "WB/2026/00028");
        await env.CompleteSecondWeightAsync(transaction.Id, 12000m);

        await env.RunWorkerUntilIdleAsync();

        var posts = env.Server.Posts.ToList();
        posts[0].Body.Should().Be("""{"gate_pass_no":"GP/2026/00046","gross_weight":12700.5,"weighbridge_no":"WB/2026/00028"}""");
        posts[1].Body.Should().Be("""{"weighbridge_no":"WB/2026/00028","tare_weight":12000}""");
        env.Erp.Records.Keys.Should().Equal("WB/2026/00028");
        env.Erp.Records["WB/2026/00028"].State.Should().Be("second_done");
        (await env.TransactionAsync(transaction.Id)).ErpRecordNumber.Should().Be("WB/2026/00028");
    }

    [Fact]
    public async Task WithoutAChosenRecord_SeveralOpenDrafts_AreRefusedByTheErp_AndGoToReview()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var row = Dispatch();
        row.OpenRecords.Add(("WB/2026/00027", "draft"));
        row.OpenRecords.Add(("WB/2026/00028", "draft"));
        env.Erp.GatePasses.Add(row);
        var transaction = await env.CreateFirstWeightAsync("26-00033", Vehicle, "GP/2026/00046", kind: GatePassDocumentKind.Dispatch);

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.NeedsReview);

        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.NeedsReview);
        job.LastErrorMessage.Should().Contain("Several open dispatch records");
    }

    [Fact]
    public async Task TareNotBelowGross_IsRefusedByTheErp_AndStopsWithoutRetries_LeavingTheLocalWeightsAlone()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00034", Vehicle, "GP/2026/00012", gross: 5000m);
        await env.CompleteSecondWeightAsync(transaction.Id, 6000m);   // bypasses the application's own check on purpose

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);   // gross
        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Failed);      // tare: 400 bad_request
        env.Clock.Advance(TimeSpan.FromHours(3));
        (await env.RunWorkerOnceAsync()).Should().BeNull("a 400 is never retried without an operator");

        var tare = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare);
        tare.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        tare.LastErrorMessage.Should().Contain("less than the gross");
        (await env.TransactionAsync(transaction.Id)).SecondWeight.Should().Be(6000m);
    }

    [Fact]
    public async Task WrongFlow_FromTheErp_GoesToReview_AndTheTareIsNeverSent()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(Dispatch(gatePass: "GP/2026/00077"));
        // the local transaction was filed as Collection although the ERP pass is a Dispatch pass
        var transaction = await env.CreateFirstWeightAsync("26-00035", Vehicle, "GP/2026/00077", kind: GatePassDocumentKind.Collection);
        await env.CompleteSecondWeightAsync(transaction.Id, 4000m);

        var kinds = await env.RunWorkerUntilIdleAsync();

        kinds.Should().Equal(GatePassAttemptKind.NeedsReview);
        var gross = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        gross.LastErrorMessage.Should().Contain("other flow");
        env.Server.Posts.Should().ContainSingle();
    }

    [Fact]
    public async Task ApiKeyRejectedWithAnHtmlPage_StopsTheItem_WithAKeyMessage()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(apiKey: "expired-key");
        var transaction = await env.CreateFirstWeightAsync("26-00036", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Failed);

        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        job.LastErrorMessage.Should().Contain("API key");
        job.LastResponseSnapshot.Should().Contain("Unauthorized");
    }

    [Fact]
    public async Task LookupAnswers_FollowTheGuide_ForNotReadyAndAlreadyWeighedDispatchPasses()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.GatePasses.Add(new FakeOdooErp.GatePassRow
        {
            Vehicle = "WP NR-0001", GatePass = "GP/2026/00050", Flow = "dispatch", OperationCode = "outgoing",
            ReadyToWeigh = false, Warnings = new[] { "Dispatch gate pass is not in Arrived state." }
        });
        var weighed = Dispatch("WP WD-0002", "GP/2026/00051");
        weighed.UseNextWeightOverride = true;
        weighed.NextWeightOverride = null;
        env.Erp.GatePasses.Add(weighed);
        await using var scope = env.Provider.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<GatePassLookupService>();

        var notReady = await lookup.LookupAsync("WP NR-0001");
        var done = await lookup.LookupAsync("WP WD-0002");

        notReady.Status.Should().Be(GatePassLookupStatus.Blocked);
        notReady.Message.Should().Contain("not in Arrived state");
        done.Status.Should().Be(GatePassLookupStatus.Blocked);
        done.Message.Should().Contain("nothing left to weigh");
    }

    // ---------------------------------------------------------------- ERP answers that need a person

    [Theory]
    [InlineData(409, "invalid_state", ErpSyncStatus.NeedsReview)]
    [InlineData(409, "multiple_records", ErpSyncStatus.NeedsReview)]
    [InlineData(422, "invalid_state", ErpSyncStatus.NeedsReview)]
    [InlineData(400, "bad_request", ErpSyncStatus.PermanentlyFailed)]
    [InlineData(403, "forbidden", ErpSyncStatus.PermanentlyFailed)]
    [InlineData(404, "not_found", ErpSyncStatus.PermanentlyFailed)]
    public async Task BusinessStateAndInvalidRequests_AreNeverRetriedAutomatically(int status, string code, ErpSyncStatus expected)
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Erp.ForcedPostErrorStatus = status;
        env.Erp.ForcedPostErrorBody = "{\"success\":false,\"error\":{\"code\":\"" + code + "\",\"message\":\"ERP says no\"}}";
        var transaction = await env.CreateFirstWeightAsync("26-00011", Vehicle, "GP/2026/00012");

        var first = await env.RunWorkerOnceAsync();
        env.Clock.Advance(TimeSpan.FromHours(2));
        var second = await env.RunWorkerOnceAsync();

        first.Should().NotBeNull();
        second.Should().BeNull("a business-state or invalid request is not blindly retried");
        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(expected);
        job.LastErrorMessage.Should().Contain("ERP says no");
        env.Server.Posts.Should().ContainSingle();
        (await env.TransactionAsync(transaction.Id)).FirstWeight.Should().Be(9000m, "the local weighing is untouched");
    }

    [Fact]
    public async Task WrongApiKey_StopsTheItem_AndAManualRetryAfterCorrectingTheKeyDelivers()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync(apiKey: "wrong-key");
        env.Erp.GatePasses.Add(Collection());
        var transaction = await env.CreateFirstWeightAsync("26-00012", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Failed);
        var stopped = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        stopped.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        stopped.LastErrorMessage.Should().Contain("API key");

        // The Super Admin corrects the key; queued jobs always use the CURRENT connection, so a retry succeeds.
        env.LoginAs(roleId: 1);
        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();
            var current = (await settings.GetForEditAsync()).Value!;
            (await settings.SaveAsync(new GatePassSettingsSaveRequest
            {
                IsEnabled = true, BaseUrl = current.BaseUrl, NewApiKey = env.Erp.ApiKey, Configuration = current.Configuration
            })).IsSuccess.Should().BeTrue();
        }

        env.LoginAs(roleId: 4);
        await using (var scope = env.Provider.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IErpSyncQueueService>().RetryAsync(stopped.Id)).IsSuccess.Should().BeTrue();
        }

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.Delivered);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
    }

    [Fact]
    public async Task GrossAcceptedWithoutARecordNumber_NeedsReview_AndConfirmingItLinksTheRecord()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        env.Server.Handler = request => request.Path.EndsWith("/gross")
            ? new MockResponse { Body = """{"success":true,"data":{}}""" }
            : env.Erp.Handle(request);
        var transaction = await env.CreateFirstWeightAsync("26-00013", Vehicle, "GP/2026/00012");

        (await env.RunWorkerOnceAsync()).Should().Be(GatePassAttemptKind.NeedsReview);

        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        job.Status.Should().Be(ErpSyncStatus.NeedsReview);
        job.LastErrorMessage.Should().Contain("did not return an ERP record number");
        (await env.TransactionAsync(transaction.Id)).ErpRecordNumber.Should().BeNull("no record is invented");
    }

    // ---------------------------------------------------------------- duplicates and concurrency

    [Fact]
    public async Task OnlyOneWorkerCanClaimAJob_AndATransactionHasOneGrossAndOneTare()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00014", Vehicle, "GP/2026/00012");

        var claims = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var scope = env.Provider.CreateAsyncScope();
            try
            {
                return await scope.ServiceProvider.GetRequiredService<GatePassSyncProcessor>().ClaimNextAsync(CancellationToken.None);
            }
            catch (DbUpdateConcurrencyException)
            {
                return null;
            }
        }));

        claims.Count(x => x is not null).Should().Be(1, "duplicate simultaneous sync attempts are prevented");
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).AttemptCount.Should().Be(1);

        // a second gross job for the same transaction cannot even be stored
        var act = async () =>
        {
            await using var scope = env.Provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
            var tracked = await context.WeighTransactions.FirstAsync(x => x.Id == transaction.Id);
            await scope.ServiceProvider.GetRequiredService<IGatePassSyncService>().QueueGrossAsync(tracked);
            await context.SaveChangesAsync();
        };
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task ManyWeighingsAndTheWorkerTogether_CauseNoSqlConcurrencyErrors()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var problems = new global::System.Collections.Concurrent.ConcurrentBag<string>();

        var tasks = Enumerable.Range(1, 8).Select(async i =>
        {
            try
            {
                var transaction = await env.CreateFirstWeightAsync($"26-01{i:D3}", $"WP AB-{1000 + i}", $"GP/2026/{i:D5}", 9000m + i);
                await env.CompleteSecondWeightAsync(transaction.Id, 4000m);
                return (long?)transaction.Id;
            }
            catch (Exception ex)
            {
                problems.Add("weighing " + i + ": " + ex);
                return null;
            }
        }).ToList();

        var worker = Task.Run(async () =>
        {
            for (var pass = 0; pass < 60; pass++)
            {
                try
                {
                    await env.RunWorkerOnceAsync();
                }
                catch (Exception ex)
                {
                    problems.Add("worker pass " + pass + ": " + ex);
                }

                await Task.Delay(50);
            }
        });

        var ids = (await Task.WhenAll(tasks)).Where(x => x.HasValue).Select(x => x!.Value).ToList();
        await worker;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                await env.RunWorkerUntilIdleAsync(50);
                break;
            }
            catch (Exception ex)
            {
                problems.Add("final drain " + attempt + ": " + ex);
            }
        }

        problems.Should().BeEmpty("no SQL concurrency error may reach the weighing or the worker");
        ids.Should().HaveCount(8);

        foreach (var id in ids)
        {
            (await env.JobAsync(id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
            (await env.JobAsync(id, ErpSyncOperationType.GatePassTare)).Status.Should().Be(ErpSyncStatus.Succeeded);
        }

        env.Erp.Records.Should().HaveCount(8);
        env.Erp.Records.Values.Should().OnlyContain(x => x.Tare == 4000m && x.Gross > 9000m);
    }

    // ---------------------------------------------------------------- mapping changes with pending jobs

    [Fact]
    public async Task PendingJobsKeepTheirMappingVersion_AndAreRebuiltOnlyOnPurpose()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00015", Vehicle, "GP/2026/00012", gross: 9000m);
        var queued = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        queued.ConfigVersion.Should().Be(1);
        queued.PayloadSnapshot.Should().Contain("\"gross_weight\"");

        // The Super Admin renames the gross weight property (mapping version 2).
        env.LoginAs(roleId: 1);
        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();
            var current = (await settings.GetForEditAsync()).Value!;
            current.Configuration.Collection.GrossWeightField = "gross_kg";
            (await settings.SaveAsync(new GatePassSettingsSaveRequest
            {
                IsEnabled = true, BaseUrl = current.BaseUrl, Configuration = current.Configuration
            })).IsSuccess.Should().BeTrue();
        }

        // The queued job still sends exactly what it was built with.
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).PayloadSnapshot.Should().Be(queued.PayloadSnapshot);

        // A new weighing uses the new mapping.
        env.LoginAs(roleId: 4);
        var second = await env.CreateFirstWeightAsync("26-00016", "WP AB-2000", "GP/2026/00099", gross: 8000m);
        var fresh = await env.JobAsync(second.Id, ErpSyncOperationType.GatePassGross);
        fresh.ConfigVersion.Should().Be(2);
        fresh.PayloadSnapshot.Should().Be("""{"gate_pass_no":"GP/2026/00099","gross_kg":8000}""");

        // Rebuilding the old job with the current mapping is an explicit Super Admin action; weights never change.
        env.LoginAs(roleId: 1);
        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var rebuilt = await scope.ServiceProvider.GetRequiredService<GatePassJobAdminService>().RebuildWithCurrentMappingAsync(queued.Id);
            rebuilt.IsSuccess.Should().BeTrue(rebuilt.Error);
        }

        var after = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        after.PayloadSnapshot.Should().Be("""{"gate_pass_no":"GP/2026/00012","gross_kg":9000}""");
        after.ConfigVersion.Should().Be(2);
        after.Status.Should().Be(ErpSyncStatus.Pending);
        (await env.TransactionAsync(transaction.Id)).FirstWeight.Should().Be(9000m);
    }

    [Fact]
    public async Task OnlyASuperAdminCanRebuildOrConfirm()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00017", Vehicle, "GP/2026/00012");
        var job = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross);
        env.LoginAs(roleId: 2);
        await using var scope = env.Provider.CreateAsyncScope();
        var admin = scope.ServiceProvider.GetRequiredService<GatePassJobAdminService>();

        (await admin.RebuildWithCurrentMappingAsync(job.Id)).IsSuccess.Should().BeFalse();
        (await admin.ConfirmDeliveredAsync(job.Id, "WR/1")).IsSuccess.Should().BeFalse();
    }

    // ---------------------------------------------------------------- worker as hosted service

    [Fact]
    public async Task TheHostedWorker_DeliversGrossThenTare_WithoutAnyManualStep()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00018", Vehicle, "GP/2026/00012");
        await env.CompleteSecondWeightAsync(transaction.Id, 4000m);

        using var worker = new TruckMate.Infrastructure.Erp.ErpSyncBackgroundService(
            env.Provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TruckMate.Infrastructure.Erp.ErpSyncBackgroundService>.Instance,
            env.Provider.GetRequiredService<TruckMate.Application.Abstractions.System.IWorkerHealthRegistry>());
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                var tare = await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare);
                if (tare.Status == ErpSyncStatus.Succeeded)
                    break;

                await Task.Delay(300);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Succeeded);
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassTare)).Status.Should().Be(ErpSyncStatus.Succeeded);
        env.Erp.Records.Values.Single().Tare.Should().Be(4000m);
    }

    [Fact]
    public async Task WithTheIntegrationDisabled_NothingIsSent_AndPendingJobsWait()
    {
        await using var env = await GatePassIntegrationEnvironment.CreateAsync(_localDb);
        await env.EnableErpAsync();
        var transaction = await env.CreateFirstWeightAsync("26-00019", Vehicle, "GP/2026/00012");

        env.LoginAs(roleId: 1);
        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<GatePassSettingsService>();
            var current = (await settings.GetForEditAsync()).Value!;
            (await settings.SaveAsync(new GatePassSettingsSaveRequest
            {
                IsEnabled = false, BaseUrl = current.BaseUrl, Configuration = current.Configuration
            })).IsSuccess.Should().BeTrue();
        }

        (await env.RunWorkerOnceAsync()).Should().BeNull();
        env.Server.Requests.Should().BeEmpty();
        (await env.JobAsync(transaction.Id, ErpSyncOperationType.GatePassGross)).Status.Should().Be(ErpSyncStatus.Pending);
    }
}
