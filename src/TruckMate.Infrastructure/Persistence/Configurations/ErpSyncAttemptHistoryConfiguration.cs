using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ErpSyncAttemptHistoryConfiguration : IEntityTypeConfiguration<ErpSyncAttemptHistory>
{
    public void Configure(EntityTypeBuilder<ErpSyncAttemptHistory> builder)
    {
        builder.ToTable("ErpSyncAttemptHistories");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.RequestPayloadSnapshot).HasColumnType("nvarchar(max)");
        builder.Property(x => x.ResponseSnapshot).HasColumnType("nvarchar(max)");
        builder.Property(x => x.ErrorType).HasMaxLength(200);
        builder.Property(x => x.ErrorMessage).HasMaxLength(4000);
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);

        builder.HasOne<ErpSyncOutbox>()
            .WithMany()
            .HasForeignKey(x => x.ErpSyncOutboxId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.ErpSyncOutboxId, x.CreatedAtUtc })
            .HasDatabaseName("IX_ErpSyncAttemptHistories_Outbox_CreatedAt");
        builder.HasIndex(x => x.RetainUntilUtc);
    }
}
