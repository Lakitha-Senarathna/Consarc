using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ErpIntegrationProfileConfiguration : IEntityTypeConfiguration<ErpIntegrationProfile>
{
    public void Configure(EntityTypeBuilder<ErpIntegrationProfile> builder)
    {
        builder.ToTable("ErpIntegrationProfiles", table =>
        {
            table.HasCheckConstraint("CK_ErpIntegrationProfiles_RequestTimeout", "[RequestTimeoutSeconds] > 0");
            table.HasCheckConstraint("CK_ErpIntegrationProfiles_WorkerPolling", "[WorkerPollingSeconds] > 0");
            table.HasCheckConstraint("CK_ErpIntegrationProfiles_ProcessingRecovery", "[ProcessingRecoveryMinutes] > 0");
            table.HasCheckConstraint("CK_ErpIntegrationProfiles_MaxRetryCount", "[MaxRetryCount] >= 0");
            table.HasCheckConstraint("CK_ErpIntegrationProfiles_RetryDelays", "[RetryDelay1Seconds] > 0 AND [RetryDelay2Seconds] > 0 AND [RetryDelay3Seconds] > 0 AND [RetryDelay4Seconds] > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.Property(x => x.SupplierGetEnabled).IsRequired();
        builder.Property(x => x.MaterialGetEnabled).IsRequired();
        builder.Property(x => x.TransactionPostEnabled).IsRequired();
        builder.Property(x => x.SupplierInboundProtocol).IsRequired().HasDefaultValue(ErpInboundProtocol.RestApi);
        builder.Property(x => x.MaterialInboundProtocol).IsRequired().HasDefaultValue(ErpInboundProtocol.RestApi);
        builder.Property(x => x.SupplierGetEndpoint).HasMaxLength(1000);
        builder.Property(x => x.MaterialGetEndpoint).HasMaxLength(1000);
        builder.Property(x => x.TransactionPostEndpoint).HasMaxLength(1000);
        builder.Property(x => x.SupplierHttpMethod).HasMaxLength(10).IsRequired();
        builder.Property(x => x.MaterialHttpMethod).HasMaxLength(10).IsRequired();
        builder.Property(x => x.TransactionHttpMethod).HasMaxLength(10).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ApiKeyHeaderName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EncryptedApiKey).HasColumnType("nvarchar(max)");
        builder.Property(x => x.SupplierResponseMappingJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.MaterialResponseMappingJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.TransactionRequestMappingJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.SupplierHeadersJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.MaterialHeadersJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.TransactionHeadersJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.SupplierQueryParametersJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.MaterialQueryParametersJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.OdooBaseUrl).HasMaxLength(1000);
        builder.Property(x => x.OdooDatabase).HasMaxLength(200);
        builder.Property(x => x.OdooUsername).HasMaxLength(256);
        builder.Property(x => x.EncryptedOdooCredential).HasColumnType("nvarchar(max)");
        builder.Property(x => x.SupplierModel).HasMaxLength(200).IsRequired().HasDefaultValue("res.partner");
        builder.Property(x => x.SupplierDomainJson).HasColumnType("nvarchar(max)").IsRequired().HasDefaultValue("[[\"supplier_rank\",\">\",0]]");
        builder.Property(x => x.SupplierExternalIdField).HasMaxLength(200).IsRequired().HasDefaultValue("id");
        builder.Property(x => x.SupplierCodeField).HasMaxLength(200).IsRequired().HasDefaultValue("x_studio_reference");
        builder.Property(x => x.SupplierNameField).HasMaxLength(200).IsRequired().HasDefaultValue("name");
        builder.Property(x => x.SupplierActiveField).HasMaxLength(200).IsRequired().HasDefaultValue("active");
        builder.Property(x => x.SupplierIncludeInactive).IsRequired().HasDefaultValue(true);
        builder.Property(x => x.MaterialModel).HasMaxLength(200).IsRequired().HasDefaultValue("product.product");
        builder.Property(x => x.MaterialDomainJson).HasColumnType("nvarchar(max)").IsRequired().HasDefaultValue("[]");
        builder.Property(x => x.MaterialExternalIdField).HasMaxLength(200).IsRequired().HasDefaultValue("id");
        builder.Property(x => x.MaterialCodeField).HasMaxLength(200).IsRequired().HasDefaultValue("default_code");
        builder.Property(x => x.MaterialNameField).HasMaxLength(200).IsRequired().HasDefaultValue("name");
        builder.Property(x => x.MaterialActiveField).HasMaxLength(200).IsRequired().HasDefaultValue("active");
        builder.Property(x => x.MaterialIncludeInactive).IsRequired().HasDefaultValue(true);
        builder.Property(x => x.OutboundDateTimeFormat).HasMaxLength(50).IsRequired();
        builder.Property(x => x.DefaultMaterialType).HasMaxLength(100);
        builder.Property(x => x.OptionalFieldBehavior).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.IsActive)
            .IsUnique()
            .HasFilter("[IsActive] = 1")
            .HasDatabaseName("UX_ErpIntegrationProfiles_OnlyOneActive");
    }
}
