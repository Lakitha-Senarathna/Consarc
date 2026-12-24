using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class TransactionCounterConfiguration : IEntityTypeConfiguration<TransactionCounter>
{
    public void Configure(EntityTypeBuilder<TransactionCounter> builder)
    {
        builder.ToTable("TransactionCounters");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.YearValue).IsRequired();
        builder.Property(x => x.LastSequence).IsRequired();

        builder.HasIndex(x => x.YearValue)
            .IsUnique()
            .HasDatabaseName("UX_TransactionCounters_YearValue");
    }
}