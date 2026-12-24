using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using FluentAssertions;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.Security;

namespace TruckMate.Infrastructure.Tests.Anpr;

[global::System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class AnprSettingsFileStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "truckmate-anpr-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "Config", "anpr-camera.json");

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

    private sealed class ReversibleProtector : ISecretProtector
    {
        public bool FailOnUnprotect { get; set; }

        public string Protect(string plainText) =>
            "enc:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(new string(plainText.Reverse().ToArray())));

        public string Unprotect(string protectedText)
        {
            if (FailOnUnprotect)
                throw new global::System.Security.Cryptography.CryptographicException("different machine");

            var raw = Encoding.UTF8.GetString(Convert.FromBase64String(protectedText["enc:".Length..]));
            return new string(raw.Reverse().ToArray());
        }
    }

    private AnprSettingsFileStore Store(ISecretProtector? protector = null, bool restrict = false) =>
        new(protector ?? new ReversibleProtector(), new AnprSettingsFileOptions(FilePath, restrictFileAccess: restrict));

    private static AnprCameraSettings Sample(string password = "Pa55word!") =>
        new(true, "http://192.168.1.100/ISAPI/Event/notification/alertStream", "admin", password, AnprAuthenticationMode.Digest);

    private static List<FileSystemAccessRule> RulesOf(string path) =>
        new FileInfo(path).GetAccessControl()
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();

    // ---- persistence -------------------------------------------------------------------------------------------

    [Fact]
    public async Task NothingStored_DefaultsToDisabled()
    {
        var result = await Store().LoadAsync();

        result.Settings.IsEnabled.Should().BeFalse();
        result.Settings.HasPassword.Should().BeFalse();
        result.Problem.Should().BeNull();
        File.Exists(FilePath).Should().BeFalse("loading must not create anything");
    }

    [Fact]
    public async Task SettingsSurviveARestart()
    {
        await Store().SaveAsync(Sample());

        var loaded = (await Store().LoadAsync()).Settings; // a brand new store instance, as after an application restart

        loaded.IsEnabled.Should().BeTrue();
        loaded.CameraApiUrl.Should().Be("http://192.168.1.100/ISAPI/Event/notification/alertStream");
        loaded.Username.Should().Be("admin");
        loaded.Password.Should().Be("Pa55word!");
        loaded.AuthenticationMode.Should().Be(AnprAuthenticationMode.Digest);
    }

    [Fact]
    public async Task UserNameAndPassword_AreNeverWrittenInPlainText()
    {
        await Store().SaveAsync(Sample("Pa55word!"));

        var text = await File.ReadAllTextAsync(FilePath);

        text.Should().NotContain("Pa55word!");
        text.Should().NotContain("!drow55aP", "not even in the test protector's reversed form");
        text.Should().NotContain("admin", "the user name is part of the protected credentials too");
        text.Should().Contain("protectedCredentials");
        text.Should().Contain("enc:");
        text.Should().Contain("192.168.1.100", "the non-secret camera address stays readable for support");
    }

    [Fact]
    public async Task SavingWithoutCredentials_StoresNoCredentialField()
    {
        await Store().SaveAsync(new AnprCameraSettings(false, "http://x/y", string.Empty, null, AnprAuthenticationMode.Basic));

        var loaded = (await Store().LoadAsync()).Settings;

        loaded.HasPassword.Should().BeFalse();
        loaded.Username.Should().BeEmpty();
        loaded.AuthenticationMode.Should().Be(AnprAuthenticationMode.Basic);
        loaded.IsEnabled.Should().BeFalse();
        (await File.ReadAllTextAsync(FilePath)).Should().NotContain("protectedCredentials");
    }

    [Fact]
    public async Task CredentialsThatCannotBeDecrypted_AreReportedAsAProblem_NotAsACrash()
    {
        await Store().SaveAsync(Sample());

        var result = await Store(new ReversibleProtector { FailOnUnprotect = true }).LoadAsync();

        result.Settings.HasPassword.Should().BeFalse();
        result.Settings.CameraApiUrl.Should().Be("http://192.168.1.100/ISAPI/Event/notification/alertStream", "the non-secret settings are still usable");
        result.Problem.Should().Contain("credentials cannot be read");
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("[]")]
    public async Task DamagedFile_DisablesAnpr_WithAFriendlyProblem(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, content);

        var result = await Store().LoadAsync();

        result.Settings.IsEnabled.Should().BeFalse();
        result.Problem.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData(99)]
    [InlineData(1)]
    public async Task FileInAnUnknownFormat_IsNotMisread(int version)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, "{\"version\": " + version + ", \"enabled\": true, \"cameraApiUrl\": \"http://x/y\"}");

        var result = await Store().LoadAsync();

        result.Settings.IsEnabled.Should().BeFalse();
        result.Problem.Should().Contain("unknown format");
    }

    [Fact]
    public async Task Save_ReplacesTheFileAtomically_AndLeavesNoTemporaryFiles()
    {
        var store = Store();
        await store.SaveAsync(Sample("first"));
        await store.SaveAsync(Sample("second"));

        (await store.LoadAsync()).Settings.Password.Should().Be("second");
        Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Should().ContainSingle().Which.Should().Be(FilePath);
    }

    [Fact]
    public async Task ConcurrentSaves_NeverCorruptTheFile()
    {
        var store = Store();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => store.SaveAsync(Sample($"password-{i}"))));

        var loaded = await store.LoadAsync();
        loaded.Problem.Should().BeNull();
        loaded.Settings.Password.Should().StartWith("password-");
        Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Should().ContainSingle();
    }

    // ---- file permissions ---------------------------------------------------------------------------------------

    [Fact]
    public async Task RestrictedFile_CanBeReadAndRewritten_ByTheSavingAccount()
    {
        var store = Store(restrict: true);

        await store.SaveAsync(Sample("one"));
        await store.SaveAsync(Sample("two"));

        (await store.LoadAsync()).Settings.Password.Should().Be("two");
    }

    [Fact]
    public async Task FilePermissions_AreExplicit_AndNotTiedToTheUserWhoSavedIt()
    {
        if (!OperatingSystem.IsWindows())
            return;

        await Store(restrict: true).SaveAsync(Sample());

        var security = new FileInfo(FilePath).GetAccessControl();
        var rules = RulesOf(FilePath);

        security.AreAccessRulesProtected.Should().BeTrue("nothing is inherited from the folder");
        rules.Should().OnlyContain(r => !r.IsInherited && r.AccessControlType == AccessControlType.Allow);

        var sids = rules.Select(r => r.IdentityReference.Value).ToList();
        sids.Should().Contain("S-1-5-18", "SYSTEM");
        sids.Should().Contain("S-1-5-32-544", "Administrators");
        sids.Should().Contain("S-1-5-32-545", "the local Users group, i.e. every Windows account that operates TruckMate");
        sids.Should().NotContain("S-1-1-0", "Everyone");
        sids.Should().NotContain("S-1-5-11", "Authenticated Users");
        sids.Should().NotContain("S-1-5-7", "Anonymous");
        sids.Should().HaveCount(3, "no per-user entry: the profile of the saving user is irrelevant");

        var operators = rules.Single(r => r.IdentityReference.Value == "S-1-5-32-545");
        operators.FileSystemRights.HasFlag(FileSystemRights.Read).Should().BeTrue();
        operators.FileSystemRights.HasFlag(FileSystemRights.Write).Should().BeTrue();
        operators.FileSystemRights.HasFlag(FileSystemRights.ChangePermissions).Should().BeFalse("operators cannot change permissions");
        operators.FileSystemRights.HasFlag(FileSystemRights.TakeOwnership).Should().BeFalse();
    }

    [Fact]
    public async Task AnotherStoreInstance_CanReadAndRewriteTheRestrictedFile_ThroughGroupMembership()
    {
        await Store(restrict: true).SaveAsync(Sample("one"));

        var second = Store(restrict: true);
        (await second.LoadAsync()).Settings.Password.Should().Be("one");
        await second.SaveAsync(Sample("two"));

        (await Store(restrict: true).LoadAsync()).Settings.Password.Should().Be("two");
    }

    [Fact]
    public async Task ACustomOperatorGroup_ReplacesTheUsersGroup()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var store = new AnprSettingsFileStore(
            new ReversibleProtector(),
            new AnprSettingsFileOptions(FilePath, restrictFileAccess: true, operatorGroup: @"BUILTIN\Administrators"));
        await store.SaveAsync(Sample());

        var sids = RulesOf(FilePath).Select(r => r.IdentityReference.Value).ToList();

        sids.Should().NotContain("S-1-5-32-545");
        sids.Should().Contain("S-1-5-32-544");
    }

    private AnprSettingsFileStore StoreWithGroup(string group) => new(
        new ReversibleProtector(),
        new AnprSettingsFileOptions(FilePath, restrictFileAccess: true, operatorGroup: group));

    [Fact]
    public async Task AnUnresolvableOperatorGroup_IsAConfigurationError_NothingIsWritten_AndAccessIsNeverWidened()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var group = "No Such Group " + Guid.NewGuid().ToString("N");

        var act = async () => await StoreWithGroup(group).SaveAsync(Sample());

        var thrown = await act.Should().ThrowAsync<TruckMate.Application.Abstractions.Anpr.AnprSettingsAccessException>();
        thrown.Which.Message.Should().Contain(group).And.Contain("cannot be resolved").And.Contain("Anpr:OperatorGroup");
        thrown.Which.Message.Should().Contain("NOT widened to the Users group");
        File.Exists(FilePath).Should().BeFalse("nothing is written under a policy that cannot be secured");
        Directory.Exists(Path.GetDirectoryName(FilePath)!).Should().BeFalse();
    }

    [Fact]
    public async Task AnUnresolvableGroup_LeavesAnExistingFileAndItsPermissionsExactlyAsTheyWere()
    {
        if (!OperatingSystem.IsWindows())
            return;

        await Store(restrict: true).SaveAsync(Sample("original"));
        var before = RulesOf(FilePath).Select(r => r.IdentityReference.Value).OrderBy(x => x).ToList();
        var bytesBefore = await File.ReadAllBytesAsync(FilePath);

        var act = async () => await StoreWithGroup("No Such Group " + Guid.NewGuid().ToString("N")).SaveAsync(Sample("changed"));
        await act.Should().ThrowAsync<TruckMate.Application.Abstractions.Anpr.AnprSettingsAccessException>();

        (await File.ReadAllBytesAsync(FilePath)).Should().Equal(bytesBefore);
        RulesOf(FilePath).Select(r => r.IdentityReference.Value).OrderBy(x => x).Should().Equal(before);
        Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Should().ContainSingle("no temporary file is left behind");
    }

    [Fact]
    public async Task AnUnresolvableGroup_IsReportedOnEveryLoad_WhileTheExistingSettingsKeepWorking()
    {
        if (!OperatingSystem.IsWindows())
            return;

        await Store(restrict: true).SaveAsync(Sample("works"));
        var group = "No Such Group " + Guid.NewGuid().ToString("N");

        var loaded = await StoreWithGroup(group).LoadAsync();

        loaded.Settings.Password.Should().Be("works", "the running service must not be disturbed by a bad group name");
        loaded.Problem.Should().Contain(group).And.Contain("cannot be resolved");
    }

    [Theory]
    [InlineData("Everyone")]
    [InlineData(@"NT AUTHORITY\Authenticated Users")]
    [InlineData(@"NT AUTHORITY\ANONYMOUS LOGON")]
    public async Task ABroadGroup_IsRejected_AsTooBroadForCredentials(string group)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var act = async () => await StoreWithGroup(group).SaveAsync(Sample());

        var thrown = await act.Should().ThrowAsync<TruckMate.Application.Abstractions.Anpr.AnprSettingsAccessException>();
        thrown.Which.Message.Should().Contain("too broad");
        File.Exists(FilePath).Should().BeFalse();
    }

    [Fact]
    public async Task WithoutAConfiguredGroup_TheUsersGroupIsTheDocumentedDefault()
    {
        if (!OperatingSystem.IsWindows())
            return;

        await Store(restrict: true).SaveAsync(Sample());

        RulesOf(FilePath).Select(r => r.IdentityReference.Value).Should().Contain("S-1-5-32-545");
        (await Store(restrict: true).LoadAsync()).Problem.Should().BeNull();
    }

    [Fact]
    public async Task WhenPermissionsAreNotManaged_AGroupNameIsIrrelevant()
    {
        var store = new AnprSettingsFileStore(
            new ReversibleProtector(),
            new AnprSettingsFileOptions(FilePath, restrictFileAccess: false, operatorGroup: "No Such Group"));

        await store.SaveAsync(Sample());

        (await store.LoadAsync()).Problem.Should().BeNull();
    }

    // ---- stale plate duration persistence -----------------------------------------------------------------------

    [Fact]
    public async Task TheStalePlateDuration_IsSavedInTheWorkstationFile_AndSurvivesARestart()
    {
        var settings = Sample().WithStalePlateProtectionSeconds(300);

        await Store().SaveAsync(settings);

        (await File.ReadAllTextAsync(FilePath)).Should().Contain("\"stalePlateProtectionSeconds\": 300");
        var loaded = await Store().LoadAsync();
        loaded.Settings.StalePlateProtectionSeconds.Should().Be(300);
        loaded.Problem.Should().BeNull();
    }

    [Fact]
    public async Task AFileWithoutTheSetting_UsesTheDefaultOf120Seconds()
    {
        // A file written before the setting existed.
        await Store().SaveAsync(Sample());
        var json = await File.ReadAllTextAsync(FilePath);
        await File.WriteAllTextAsync(FilePath, global::System.Text.RegularExpressions.Regex.Replace(json, "\"stalePlateProtectionSeconds\": \\d+,?\\s*", string.Empty));

        var loaded = await Store().LoadAsync();

        loaded.Settings.StalePlateProtectionSeconds.Should().Be(120);
        loaded.Problem.Should().BeNull();
        loaded.Settings.Password.Should().Be("Pa55word!", "the rest of the file is read as before");
    }

    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    [InlineData(100000)]
    public async Task AnOutOfRangeValueInTheFile_FallsBackToTheDefault_AndIsReported(int seconds)
    {
        await Store().SaveAsync(Sample());
        var json = await File.ReadAllTextAsync(FilePath);
        await File.WriteAllTextAsync(FilePath, global::System.Text.RegularExpressions.Regex.Replace(json, "\"stalePlateProtectionSeconds\": \\d+", "\"stalePlateProtectionSeconds\": " + seconds));

        var loaded = await Store().LoadAsync();

        loaded.Settings.StalePlateProtectionSeconds.Should().Be(120);
        loaded.Problem.Should().Contain("Stale Plate Protection Duration").And.Contain("15 to 600");
    }

    // ---- DPAPI --------------------------------------------------------------------------------------------------

    [Fact]
    public void DpapiProtector_RoundTrips_HidesTheValue_AndIsIsolatedFromOtherSecrets()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var protector = new AnprDpapiSecretProtector();
        var blob = protector.Protect("{\"username\":\"admin\",\"password\":\"Dpapi-Secret-42\"}");

        blob.Should().NotContain("Dpapi-Secret-42");
        Encoding.UTF8.GetString(Convert.FromBase64String(blob)).Should().NotContain("Dpapi-Secret-42");
        protector.Unprotect(blob).Should().Contain("Dpapi-Secret-42");

        // Own entropy: the ERP API-key protector cannot read it, and the ANPR protector cannot read the ERP secret.
        var erp = new WindowsDpapiSecretProtector();
        var readAnprWithErp = () => erp.Unprotect(blob);
        readAnprWithErp.Should().Throw<global::System.Security.Cryptography.CryptographicException>();

        var erpBlob = erp.Protect("erp-api-key");
        var readErpWithAnpr = () => protector.Unprotect(erpBlob);
        readErpWithAnpr.Should().Throw<global::System.Security.Cryptography.CryptographicException>();
    }

    [Fact]
    public async Task RealDpapi_StoredFile_ContainsNeitherUserNameNorPassword()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var store = Store(new AnprDpapiSecretProtector(), restrict: true);
        await store.SaveAsync(new AnprCameraSettings(true, "http://192.168.1.100/x", "camera-user-77", "Dpapi-Secret-42", AnprAuthenticationMode.Digest));

        var text = await File.ReadAllTextAsync(FilePath);
        text.Should().NotContain("Dpapi-Secret-42").And.NotContain("camera-user-77");

        var loaded = (await store.LoadAsync()).Settings;
        loaded.Username.Should().Be("camera-user-77");
        loaded.Password.Should().Be("Dpapi-Secret-42");
    }
}
