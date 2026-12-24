using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class PdfGenerationJobConfiguration : IEntityTypeConfiguration<PdfGenerationJob>
{
    public void Configure(EntityTypeBuilder<PdfGenerationJob> builder)
    {
        builder.ToTable("PdfGenerationJobs");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TransactionNumber).HasMaxLength(50).IsRequired();
        builder.Property(x => x.VersionType).IsRequired();
        builder.Property(x => x.Status).IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(4000);
        builder.Property(x => x.FinalFilePath).HasMaxLength(500);
        builder.Property(x => x.MaxAttempts).IsRequired();
        builder.Property(x => x.Attempts).IsRequired();
        builder.Property(x => x.CreatedAtJobUtc).IsRequired();
        builder.Property(x => x.UpdatedAtUtc).IsRequired();

        builder.HasOne<WeighTransaction>()
            .WithMany()
            .HasForeignKey(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.NextAttemptAtUtc);
        builder.HasIndex(x => new { x.WeighTransactionId, x.VersionType, x.Status });
        builder.HasIndex(x => new { x.Status, x.NextAttemptAtUtc, x.CreatedAtJobUtc })
            .HasDatabaseName("IX_PdfGenerationJobs_PendingPoll");
    }
}
