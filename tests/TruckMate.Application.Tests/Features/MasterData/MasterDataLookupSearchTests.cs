using FluentAssertions;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Features.MasterData.Services;

namespace TruckMate.Application.Tests.Features.MasterData;

public sealed class MasterDataLookupSearchTests
{
    [Fact]
    public void Suppliers_RanksCodeAndNameMatchesInRequiredOrder()
    {
        var source = new[]
        {
            Supplier(1, "X-ABC-X", "Other"),
            Supplier(2, "ABC-2", "Other"),
            Supplier(3, "Z-1", "ABC Name"),
            Supplier(4, "ABC", "Other"),
            Supplier(5, "Z-2", "Name ABC")
        };

        var result = MasterDataLookupSearch.Suppliers(source, "  abc  ");

        result.Select(x => x.Id).Should().ContainInOrder(4, 2, 3, 1, 5);
    }

    [Fact]
    public void Materials_IsCaseInsensitiveExcludesInactiveAndCapsResultsAtTwentyFive()
    {
        var source = Enumerable.Range(1, 30)
            .Select(id => Material(id, $"mat-{id:D2}", $"Pepper {id:D2}", isActive: id != 1))
            .ToArray();

        var result = MasterDataLookupSearch.Materials(source, " MAT- ", limit: 100);

        result.Should().HaveCount(25);
        result.Should().OnlyContain(x => x.IsActive);
        result.Should().NotContain(x => x.Id == 1);
    }

    [Fact]
    public void Suppliers_WithDefaultLimit_ReturnsAtMostTwentySuggestions()
    {
        var source = Enumerable.Range(1, 30)
            .Select(id => Supplier(id, $"SUP-{id:D2}", $"Supplier {id:D2}"))
            .ToArray();

        MasterDataLookupSearch.Suppliers(source, "SUP-").Should().HaveCount(20);
    }

    [Fact]
    public void Search_WhenTextIsBlank_ReturnsNoSuggestions()
    {
        MasterDataLookupSearch.Suppliers(new[] { Supplier(1, "SUP001", "Supplier") }, "  ")
            .Should().BeEmpty();
        MasterDataLookupSearch.Materials(new[] { Material(1, "MAT001", "Material") }, null)
            .Should().BeEmpty();
    }

    private static SupplierLookupDto Supplier(int id, string code, string name, bool isActive = true) =>
        new(id, code, name, null, null, "Local", false, isActive, Normalize(code), Normalize(name));

    private static MaterialLookupDto Material(int id, string code, string name, bool isActive = true) =>
        new(id, code, name, "General", "Local", false, isActive, Normalize(code), Normalize(name));

    private static string Normalize(string value) => value.Trim().ToUpperInvariant();
}
