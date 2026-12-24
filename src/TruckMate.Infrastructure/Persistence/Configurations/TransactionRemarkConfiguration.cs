using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class TransactionRemarkConfiguration : IEntityTypeConfiguration<TransactionRemark>
{
    public void Configure(EntityTypeBuilder<TransactionRemark> builder)
    {
        builder.ToTable("TransactionRemarks");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Text).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.IsInitial).IsRequired();
        builder.Property(x => x.CreatedAtUtc).IsRequired();
    }
}