using FluentAssertions;
using TruckMate.Application.Anpr;

namespace TruckMate.Application.Tests.Anpr;

public sealed class AnprSettingsValidatorTests
{
    private const string GoodUrl = "http://192.168.1.100/ISAPI/Event/notification/alertStream";
    private const string GoodSnapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture";

    private static AnprCameraSettings Settings(
        string url = GoodUrl,
        string user = "admin",
        string? password = "secret",
        bool enabled = true,
        AnprAuthenticationMode mode = AnprAuthenticationMode.Digest,
        string snapshotUrl = GoodSnapshotUrl) =>
        new(enabled, url, user, password, mode, snapshotUrl: snapshotUrl);

    [Fact]
    public void CompleteHttpSettings_AreValid()
    {
        var result = AnprSettingsValidator.Validate(Settings(), requireComplete: true);

        result.IsValid.Should().BeTrue();
        result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void HttpsEndpoint_IsValid()
    {
        AnprSettingsValidator.Validate(Settings(url: "https://camera.local:8443/ISAPI/Event/notification/alertStream"), true)
            .IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingUrl_IsRejected_WhenEnabling(string url)
    {
        var result = AnprSettingsValidator.Validate(Settings(url: url), requireComplete: true);

        result.IsValid.Should().BeFalse();
        result.ErrorText.Should().Contain("Camera API URL is required");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingSnapshotUrl_IsRejected_WhenEnabling(string snapshotUrl)
    {
        var result = AnprSettingsValidator.Validate(Settings(snapshotUrl: snapshotUrl), requireComplete: true);

        result.IsValid.Should().BeFalse();
        result.ErrorText.Should().Contain("Snapshot URL is required");
    }

    [Theory]
    [InlineData("192.168.1.100/ISAPI/Event/notification/alertStream")]
    [InlineData("not a url")]
    [InlineData("ftp://192.168.1.100/stream")]
    [InlineData("file:///c:/windows/win.ini")]
    [InlineData("http://")]
    public void InvalidUrls_AreRejectedWithFriendlyMessage(string url)
    {
        var result = AnprSettingsValidator.Validate(Settings(url: url), requireComplete: true);

        result.IsValid.Should().BeFalse();
        result.ErrorText.Should().Contain("Camera API URL");
    }

    [Fact]
    public void CredentialsInsideTheUrl_AreRejected()
    {
        var result = AnprSettingsValidator.Validate(Settings(url: "http://admin:hunter2@192.168.1.100/stream"), true);

        result.IsValid.Should().BeFalse();
        result.ErrorText.Should().Contain("Username and Password fields");
        result.ErrorText.Should().NotContain("hunter2");
    }

    [Fact]
    public void MissingCredentials_AreRejected_WhenEnabling()
    {
        var result = AnprSettingsValidator.Validate(Settings(user: "", password: null), requireComplete: true);

        result.Errors.Should().Contain(e => e.Contains("Username is required"));
        result.Errors.Should().Contain(e => e.Contains("Password is required"));
    }

    [Fact]
    public void DisabledAndEmpty_IsValid_SoAConfigurationCanBeClearedOrParked()
    {
        var result = AnprSettingsValidator.Validate(AnprCameraSettings.Disabled, requireComplete: false);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void DisabledWithBadUrl_StillReportsTheUrl()
    {
        var result = AnprSettingsValidator.Validate(Settings(url: "nonsense", enabled: false), requireComplete: false);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void BasicAuthOverPlainHttp_WarnsButIsAllowed()
    {
        var result = AnprSettingsValidator.Validate(Settings(mode: AnprAuthenticationMode.Basic), requireComplete: true);

        result.IsValid.Should().BeTrue();
        result.Warnings.Should().ContainSingle(w => w.Contains("unencrypted"));
    }

    [Fact]
    public void BasicAuthOverHttps_DoesNotWarn()
    {
        var result = AnprSettingsValidator.Validate(
            Settings(url: "https://camera.local/ISAPI/Event/notification/alertStream", mode: AnprAuthenticationMode.Basic),
            requireComplete: true);

        result.IsValid.Should().BeTrue();
        result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void ControlCharactersInCredentials_AreRejected()
    {
        var result = AnprSettingsValidator.Validate(Settings(user: "adm\r\nin", password: "pa\u0000ss"), true);

        result.Errors.Should().Contain(e => e.Contains("Username contains"));
        result.Errors.Should().Contain(e => e.Contains("Password contains"));
    }

    [Fact]
    public void SettingsToString_NeverContainsThePassword()
    {
        Settings(password: "TopSecret!").ToString().Should().NotContain("TopSecret!");
        new AnprConfigurationRequest { NewPassword = "TopSecret!" }.ToString().Should().NotContain("TopSecret!");
    }

    [Fact]
    public void TryParseEndpoint_RejectsUserInfoAndWrongSchemes()
    {
        AnprSettingsValidator.TryParseEndpoint(GoodUrl).Should().NotBeNull();
        AnprSettingsValidator.TryParseEndpoint("http://a:b@host/x").Should().BeNull();
        AnprSettingsValidator.TryParseEndpoint("ws://host/x").Should().BeNull();
        AnprSettingsValidator.TryParseEndpoint(null).Should().BeNull();
    }
}
