using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ErpMasterDataSyncItemConfiguration : IEntityTypeConfiguration<ErpMasterDataSyncItem>
{
    public void Configure(EntityTypeBuilder<ErpMasterDataSyncItem> builder)
    {
        builder.ToTable("ErpMasterDataSyncItems");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ErpMasterDataSyncRunId).IsRequired();
        builder.Property(x => x.SourceIndex).IsRequired();
        builder.Property(x => x.Action).IsRequired();
        builder.Property(x => x.ExternalId).HasMaxLength(100);
        builder.Property(x => x.Code).HasMaxLength(50);
        builder.Property(x => x.NormalizedCode).HasMaxLength(50);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.MaterialType).HasMaxLength(100);
        builder.Property(x => x.ExistingNameSnapshot).HasMaxLength(200);
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.Property(x => x.ConflictResolution).IsRequired();
        builder.Property(x => x.CreatedAtUtc).IsRequired();

        builder.HasIndex(x => x.ErpMasterDataSyncRunId);
        builder.HasIndex(x => x.Action);
        builder.HasIndex(x => x.NormalizedCode);
    }
}
