using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ErpSyncOutboxConfiguration : IEntityTypeConfiguration<ErpSyncOutbox>
{
    public void Configure(EntityTypeBuilder<ErpSyncOutbox> builder)
    {
        builder.ToTable("ErpSyncOutbox", table =>
        {
            table.HasCheckConstraint("CK_ErpSyncOutbox_AttemptCount", "[AttemptCount] >= 0");
            table.HasCheckConstraint("CK_ErpSyncOutbox_MaxRetryCount", "[MaxRetryCount] >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TransactionNumber).HasMaxLength(50).IsRequired();
        builder.Property(x => x.OperationType).IsRequired();
        builder.Property(x => x.Status).IsRequired();
        builder.Property(x => x.ExternalReference).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ExternalRecordId).HasMaxLength(100);
        builder.Property(x => x.PayloadSnapshot).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(x => x.PayloadHash).HasMaxLength(128).IsRequired();
        builder.Property(x => x.CanonicalTransactionSnapshotJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(x => x.LastErrorMessage).HasMaxLength(4000);
        builder.Property(x => x.LastResponseSnapshot).HasColumnType("nvarchar(max)");
        builder.Property(x => x.ProfileSnapshotJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(x => x.EncryptedCredentialSnapshot).HasColumnType("nvarchar(max)");
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<WeighTransaction>()
            .WithMany()
            .HasForeignKey(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(x => x.GatePassNumber).HasMaxLength(100);

        // Optional: Gate Pass jobs belong to the Gate Pass settings, not to a legacy ERP profile.
        builder.HasOne<ErpIntegrationProfile>()
            .WithMany()
            .HasForeignKey(x => x.ErpIntegrationProfileId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.GatePassNumber, x.OperationType })
            .HasFilter("[GatePassNumber] IS NOT NULL")
            .HasDatabaseName("IX_ErpSyncOutbox_GatePass_Operation");

        // One gross and one tare job per transaction, whatever happens (repeated saves, retries, double clicks).
        builder.HasIndex(x => new { x.WeighTransactionId, x.OperationType })
            .IsUnique()
            .HasFilter("[GatePassNumber] IS NOT NULL")
            .HasDatabaseName("UX_ErpSyncOutbox_GatePass_Transaction_Operation");

        builder.HasIndex(x => new { x.WeighTransactionId, x.ErpIntegrationProfileId, x.OperationType })
            .IsUnique()
            .HasDatabaseName("UX_ErpSyncOutbox_Transaction_Profile_Operation");
        builder.HasIndex(x => x.ExternalReference)
            .IsUnique()
            .HasDatabaseName("UX_ErpSyncOutbox_ExternalReference");
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.NextAttemptAtUtc);
        builder.HasIndex(x => new { x.Status, x.NextAttemptAtUtc, x.CreatedAtUtc })
            .HasDatabaseName("IX_ErpSyncOutbox_Status_NextAttempt_CreatedAt");
        builder.HasIndex(x => new { x.Status, x.ProcessingStartedAtUtc })
            .HasDatabaseName("IX_ErpSyncOutbox_Status_ProcessingStarted");
        builder.HasIndex(x => x.ProcessingStartedAtUtc);
        builder.HasIndex(x => x.CreatedAtUtc);
    }
}
