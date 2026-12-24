using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Tests.Persistence;

public sealed class ErpAndBagModelConfigurationTests
{
    [Fact]
    public void Model_ContainsSqlServerSpecificFilteredIndexesAndPrecision()
    {
        using var context = CreateContext();
        var model = context.Model;

        var bag = model.FindEntityType(typeof(Bag));
        bag.Should().NotBeNull();
        bag!.FindProperty(nameof(Bag.UnitWeightGrams))!.GetColumnType().Should().Be("decimal(18,3)");
        bag.GetIndexes().Should().NotContain(x => x.GetDatabaseName() == "UX_Bags_OnlyOneActive");

        var profile = model.FindEntityType(typeof(ErpIntegrationProfile));
        profile.Should().NotBeNull();
        profile!.GetIndexes().Should().Contain(x =>
            x.GetDatabaseName() == "UX_ErpIntegrationProfiles_OnlyOneActive" && x.GetFilter() == "[IsActive] = 1");
        profile.FindProperty(nameof(ErpIntegrationProfile.SupplierInboundProtocol))!.IsNullable.Should().BeFalse();
        profile.FindProperty(nameof(ErpIntegrationProfile.MaterialInboundProtocol))!.IsNullable.Should().BeFalse();
        profile.FindProperty(nameof(ErpIntegrationProfile.SupplierInboundProtocol))!.GetDefaultValue().Should().Be(ErpInboundProtocol.RestApi);
        profile.FindProperty(nameof(ErpIntegrationProfile.MaterialInboundProtocol))!.GetDefaultValue().Should().Be(ErpInboundProtocol.RestApi);
        profile.FindProperty(nameof(ErpIntegrationProfile.EncryptedOdooCredential))!.GetColumnType().Should().Be("nvarchar(max)");
        profile.FindProperty(nameof(ErpIntegrationProfile.SupplierCodeField))!.GetMaxLength().Should().Be(200);
        profile.FindProperty(nameof(ErpIntegrationProfile.SupplierCodeField))!.GetDefaultValue().Should().Be("x_studio_reference");
        profile.FindProperty(nameof(ErpIntegrationProfile.MaterialCodeField))!.GetMaxLength().Should().Be(200);
        profile.FindProperty(nameof(ErpIntegrationProfile.MaterialCodeField))!.GetDefaultValue().Should().Be("default_code");

        var detail = model.FindEntityType(typeof(WeighTransactionBagDetail));
        detail.Should().NotBeNull();
        detail!.FindProperty(nameof(WeighTransactionBagDetail.FinalNetWeightKilograms))!.GetColumnType().Should().Be("decimal(18,6)");
        detail.FindProperty(nameof(WeighTransactionBagDetail.QualityDeductionMode))!.IsNullable.Should().BeFalse();
        var line = model.FindEntityType(typeof(WeighTransactionBagLine));
        line.Should().NotBeNull();
        line!.GetIndexes().Should().Contain(x => x.IsUnique &&
            x.Properties.Select(p => p.Name).SequenceEqual(new[] { "WeighTransactionId", "BagId" }));
        detail.GetIndexes().Should().Contain(x =>
            x.GetDatabaseName() == "UX_WeighTransactionBagDetails_WeighTransactionId" && x.IsUnique);

        var outbox = model.FindEntityType(typeof(ErpSyncOutbox));
        outbox.Should().NotBeNull();
        outbox!.GetIndexes().Should().Contain(x =>
            x.GetDatabaseName() == "UX_ErpSyncOutbox_Transaction_Profile_Operation" && x.IsUnique);
        outbox.GetIndexes().Should().Contain(x =>
            x.GetDatabaseName() == "UX_ErpSyncOutbox_ExternalReference" && x.IsUnique);

        var syncRun = model.FindEntityType(typeof(ErpMasterDataSyncRun));
        syncRun.Should().NotBeNull();
        syncRun!.FindProperty(nameof(ErpMasterDataSyncRun.RowVersion))!.IsConcurrencyToken.Should().BeTrue();
        syncRun.GetIndexes().Should().Contain(x =>
            x.GetDatabaseName() == "IX_ErpMasterDataSyncRuns_Type_StartedAtUtc");

        var syncItem = model.FindEntityType(typeof(ErpMasterDataSyncItem));
        syncItem.Should().NotBeNull();
        syncItem!.FindProperty(nameof(ErpMasterDataSyncItem.SourceIndex))!.IsNullable.Should().BeFalse();
        syncItem.FindProperty(nameof(ErpMasterDataSyncItem.Code))!.GetMaxLength().Should().Be(50);
        syncItem.GetIndexes().Should().Contain(x =>
            x.GetDatabaseName() == "IX_ErpMasterDataSyncItems_NormalizedCode");
    }

    private static TruckMateDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TruckMateDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=TruckMate_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        return new TruckMateDbContext(options);
    }
}
