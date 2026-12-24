using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class WeighTransactionBagDetailConfiguration : IEntityTypeConfiguration<WeighTransactionBagDetail>
{
    public void Configure(EntityTypeBuilder<WeighTransactionBagDetail> builder)
    {
        builder.ToTable("WeighTransactionBagDetails", table =>
        {
            table.HasCheckConstraint("CK_WeighTransactionBagDetails_BagCount", "[BagCount] IS NULL OR [BagCount] >= 0");
            table.HasCheckConstraint("CK_WeighTransactionBagDetails_BagDeduction", "[BagDeductionKilograms] >= 0");
            table.HasCheckConstraint("CK_WeighTransactionBagDetails_ScaleNet", "[ScaleNetWeightKilograms] >= 0");
            table.HasCheckConstraint("CK_WeighTransactionBagDetails_FinalNet", "[FinalNetWeightKilograms] >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.BagCodeSnapshot).HasMaxLength(50);
        builder.Property(x => x.BagNameSnapshot).HasMaxLength(200);
        builder.Property(x => x.BagUnitWeightGrams).HasColumnType("decimal(18,3)");
        builder.Property(x => x.BagUnitWeightKilograms).HasColumnType("decimal(18,6)");
        builder.Property(x => x.BagDeductionKilograms).HasColumnType("decimal(18,6)").IsRequired();
        builder.Property(x => x.ScaleNetWeightKilograms).HasColumnType("decimal(18,3)").IsRequired();
        builder.Property(x => x.FinalNetWeightKilograms).HasColumnType("decimal(18,6)").IsRequired();
        builder.Property(x => x.NetAfterBagDeductionKilograms).HasColumnType("decimal(18,6)").IsRequired();
        builder.Property(x => x.QualityDeductionMode).IsRequired();
        builder.Property(x => x.QualityDeductionPercentage).HasColumnType("decimal(9,4)");
        builder.Property(x => x.QualityDeductionQuantityKilograms).HasColumnType("decimal(18,6)");
        builder.Property(x => x.QualityDeductionKilograms).HasColumnType("decimal(18,6)").IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.WeighTransactionId)
            .IsUnique()
            .HasDatabaseName("UX_WeighTransactionBagDetails_WeighTransactionId");

        builder.HasOne<Bag>()
            .WithMany()
            .HasForeignKey(x => x.BagId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
