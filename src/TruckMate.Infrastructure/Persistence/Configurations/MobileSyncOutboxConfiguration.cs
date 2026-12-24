using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class MobileSyncOutboxConfiguration : IEntityTypeConfiguration<MobileSyncOutbox>
{
    public void Configure(EntityTypeBuilder<MobileSyncOutbox> builder)
    {
        builder.ToTable("MobileSyncOutbox");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TransactionNo)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.OperationType)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.PayloadJson)
            .HasColumnType("nvarchar(max)")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(x => x.RetryCount)
            .HasDefaultValue(0);

        builder.Property(x => x.LastError)
            .HasMaxLength(1000);

        builder.Property(x => x.CreatedAt)
            .HasDefaultValueSql("GETDATE()");

        builder.Property(x => x.LastTriedAt);

        builder.Property(x => x.SyncedAt);

        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.CreatedAt);
    }
}
