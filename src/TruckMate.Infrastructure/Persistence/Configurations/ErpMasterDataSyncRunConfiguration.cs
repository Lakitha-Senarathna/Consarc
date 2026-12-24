using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ErpMasterDataSyncRunConfiguration : IEntityTypeConfiguration<ErpMasterDataSyncRun>
{
    public void Configure(EntityTypeBuilder<ErpMasterDataSyncRun> builder)
    {
        builder.ToTable("ErpMasterDataSyncRuns", table =>
        {
            table.HasCheckConstraint("CK_ErpMasterDataSyncRuns_Counts", "[ReceivedCount] >= 0 AND [ValidCount] >= 0 AND [InsertedCount] >= 0 AND [UpdatedCount] >= 0 AND [DeactivatedCount] >= 0 AND [ReactivatedCount] >= 0 AND [SkippedCount] >= 0 AND [ConflictCount] >= 0 AND [InvalidCount] >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.MasterDataType).IsRequired();
        builder.Property(x => x.ErpIntegrationProfileId).IsRequired();
        builder.Property(x => x.Status).IsRequired();
        builder.Property(x => x.StartedAtUtc).IsRequired();
        builder.Property(x => x.CompletedAtUtc);
        builder.Property(x => x.StartedByUserId).IsRequired();
        builder.Property(x => x.StartedByUsernameSnapshot).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ErrorSummary).HasMaxLength(1000);
        builder.Property(x => x.EndpointSnapshot).HasMaxLength(1000);
        builder.Property(x => x.ResponseMappingSnapshot).HasColumnType("nvarchar(max)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasMany(x => x.Items)
            .WithOne()
            .HasForeignKey(x => x.ErpMasterDataSyncRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.MasterDataType, x.StartedAtUtc })
            .HasDatabaseName("IX_ErpMasterDataSyncRuns_Type_StartedAtUtc");
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.ErpIntegrationProfileId);
        builder.HasIndex(x => x.StartedByUserId);
    }
}
