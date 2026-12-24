using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Tests.Entities;

public sealed class MasterDataTests
{
    [Fact]
    public void Supplier_CreateLocal_TrimsAndNormalizesCode()
    {
        var supplier = Supplier.CreateLocal(" sup001 ", "Demo Supplier", null, null);

        supplier.Code.Should().Be("sup001");
        supplier.NormalizedCode.Should().Be("SUP001");
        supplier.Source.Should().Be(MasterDataSource.Local);
        supplier.ExternalId.Should().BeNull();
        supplier.IsErpManaged.Should().BeFalse();
        supplier.ConflictStatus.Should().Be(MasterDataConflictStatus.None);
    }

    [Fact]
    public void Supplier_CreateErp_SetsErpMetadata()
    {
        var syncedAt = new DateTime(2026, 7, 27, 10, 0, 0);

        var supplier = Supplier.CreateErp(" sup001 ", "Demo Supplier", " EXT-1 ", true, syncedAt, MasterDataConflictStatus.RequiresReview);

        supplier.NormalizedCode.Should().Be("SUP001");
        supplier.Source.Should().Be(MasterDataSource.Erp);
        supplier.ExternalId.Should().Be("EXT-1");
        supplier.IsErpManaged.Should().BeTrue();
        supplier.LastSyncedAtUtc.Should().Be(syncedAt);
        supplier.ConflictStatus.Should().Be(MasterDataConflictStatus.RequiresReview);
    }

    [Fact]
    public void Supplier_CreateLocal_RejectsBlankCode()
    {
        var act = () => Supplier.CreateLocal(" ", "Demo Supplier", null, null);

        act.Should().Throw<ArgumentException>()
            .WithMessage("*Supplier code is required*");
    }

    [Fact]
    public void Supplier_LocalUpdateMethod_RejectsErpManagedRecord()
    {
        var supplier = Supplier.CreateErp("SUP001", "Demo Supplier", null, true, DateTime.Now);

        var act = () => supplier.UpdateLocal("SUP002", "Changed", null, null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ERP-managed suppliers*");
    }

    [Fact]
    public void Material_CreateLocal_TrimsAndNormalizesCode()
    {
        var material = Material.CreateLocal(" mat001 ", "Cinnamon", "Spice");

        material.Code.Should().Be("mat001");
        material.NormalizedCode.Should().Be("MAT001");
        material.Source.Should().Be(MasterDataSource.Local);
        material.ExternalId.Should().BeNull();
        material.IsErpManaged.Should().BeFalse();
    }

    [Fact]
    public void Material_CreateErp_SetsErpMetadata()
    {
        var syncedAt = new DateTime(2026, 7, 27, 10, 0, 0);

        var material = Material.CreateErp(" mat001 ", "Cinnamon", "Spice", " EXT-1 ", true, syncedAt, MasterDataConflictStatus.CodeConflict);

        material.NormalizedCode.Should().Be("MAT001");
        material.Source.Should().Be(MasterDataSource.Erp);
        material.ExternalId.Should().Be("EXT-1");
        material.IsErpManaged.Should().BeTrue();
        material.ConflictStatus.Should().Be(MasterDataConflictStatus.CodeConflict);
    }

    [Fact]
    public void Material_CreateLocal_RejectsBlankCode()
    {
        var act = () => Material.CreateLocal(" ", "Cinnamon", "Spice");

        act.Should().Throw<ArgumentException>()
            .WithMessage("*Material code is required*");
    }
}
