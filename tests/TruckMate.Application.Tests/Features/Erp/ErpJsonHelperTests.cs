using System.Text.Json;
using FluentAssertions;
using TruckMate.Application.Features.Erp.Services;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpJsonHelperTests
{
    [Fact]
    public void MaskSecretsInJson_MasksNestedSecretNamesWithoutDroppingPayloadShape()
    {
        var json = """
            {
              "headers": {
                "x-api-key": "real-key",
                "Authorization": "Bearer real-token",
                "Content-Type": "application/json"
              },
              "body": {
                "supplier_code": "SUP001",
                "password": "hidden",
                "items": [
                  { "token": "nested-token", "name": "line" }
                ]
              }
            }
            """;

        var masked = ErpJsonHelper.MaskSecretsInJson(json);

        using var document = JsonDocument.Parse(masked);
        document.RootElement.GetProperty("headers").GetProperty("x-api-key").GetString().Should().Be("***");
        document.RootElement.GetProperty("headers").GetProperty("Authorization").GetString().Should().Be("***");
        document.RootElement.GetProperty("headers").GetProperty("Content-Type").GetString().Should().Be("application/json");
        document.RootElement.GetProperty("body").GetProperty("supplier_code").GetString().Should().Be("SUP001");
        document.RootElement.GetProperty("body").GetProperty("password").GetString().Should().Be("***");
        document.RootElement.GetProperty("body").GetProperty("items")[0].GetProperty("token").GetString().Should().Be("***");
        document.RootElement.GetProperty("body").GetProperty("items")[0].GetProperty("name").GetString().Should().Be("line");
    }

    [Fact]
    public void MaskSecretsInJson_ReturnsEmptyObjectForInvalidJson()
    {
        ErpJsonHelper.MaskSecretsInJson("{bad-json").Should().Be("{}");
    }
}
