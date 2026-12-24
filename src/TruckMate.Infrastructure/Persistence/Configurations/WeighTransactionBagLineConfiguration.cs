using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class WeighTransactionBagLineConfiguration : IEntityTypeConfiguration<WeighTransactionBagLine>
{
    public void Configure(EntityTypeBuilder<WeighTransactionBagLine> builder)
    {
        builder.ToTable("WeighTransactionBagLines", table =>
        {
            table.HasCheckConstraint("CK_WeighTransactionBagLines_Count", "[Count] > 0");
            table.HasCheckConstraint("CK_WeighTransactionBagLines_Deduction", "[DeductionKilograms] >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.BagCodeSnapshot).HasMaxLength(50).IsRequired();
        builder.Property(x => x.BagNameSnapshot).HasMaxLength(200).IsRequired();
        builder.Property(x => x.BagUnitWeightGrams).HasColumnType("decimal(18,3)");
        builder.Property(x => x.BagUnitWeightKilograms).HasColumnType("decimal(18,6)");
        builder.Property(x => x.DeductionKilograms).HasColumnType("decimal(18,6)");
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
        builder.HasIndex(x => new { x.WeighTransactionId, x.BagId }).IsUnique();
        builder.HasOne<Bag>().WithMany().HasForeignKey(x => x.BagId).OnDelete(DeleteBehavior.Restrict);
    }
}
