using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class WeighTransactionConfiguration : IEntityTypeConfiguration<WeighTransaction>
{
    public void Configure(EntityTypeBuilder<WeighTransaction> builder)
    {
        builder.ToTable("WeighTransactions", table =>
        {
            table.HasCheckConstraint("CK_WeighTransactions_FirstWeight", "[FirstWeight] >= 0");
            table.HasCheckConstraint("CK_WeighTransactions_SecondWeight", "[SecondWeight] IS NULL OR [SecondWeight] >= 0");
            table.HasCheckConstraint("CK_WeighTransactions_NetWeight", "[NetWeight] IS NULL OR [NetWeight] >= 0");
            table.HasCheckConstraint("CK_WeighTransactions_BagCount", "[BagCount] IS NULL OR [BagCount] >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.TransactionNumber).HasMaxLength(50).IsRequired();
        builder.Property(x => x.VehicleNumber).HasMaxLength(50).IsRequired();
        builder.Property(x => x.JobNo).HasMaxLength(50).IsRequired(false);
        builder.Property(x => x.PurchaseOrderNumber).HasMaxLength(100);
        builder.Property(x => x.BagCount);

        builder.Property(x => x.DirectionType).IsRequired();
        builder.Property(x => x.Status).IsRequired();

        builder.Property(x => x.FirstWeight).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(x => x.SecondWeight).HasColumnType("decimal(18,2)");
        builder.Property(x => x.NetWeight).HasColumnType("decimal(18,2)");

        builder.Property(x => x.DriverName).HasMaxLength(200);

        builder.Property(x => x.GatePassNumber).HasMaxLength(100);
        builder.Property(x => x.ErpFlow).HasMaxLength(50);
        builder.Property(x => x.ErpOperationCode).HasMaxLength(50);
        builder.Property(x => x.ErpDocumentKind).HasMaxLength(20);
        builder.Property(x => x.ErpRecordNumber).HasMaxLength(100);
        builder.Property(x => x.TransferNumber).HasMaxLength(100);
        builder.Property(x => x.SupplierNameSnapshot).HasMaxLength(200);
        builder.Property(x => x.MaterialNameSnapshot).HasMaxLength(200);
        builder.HasIndex(x => x.GatePassNumber)
            .HasFilter("[GatePassNumber] IS NOT NULL")
            .HasDatabaseName("IX_WeighTransactions_GatePassNumber");

        builder.Property(x => x.IsFirstWeightPrinted).IsRequired();
        builder.Property(x => x.IsManualEntry).IsRequired();

        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.TransactionNumber)
            .IsUnique()
            .HasDatabaseName("UX_WeighTransactions_TransactionNumber");
        builder.HasIndex(x => x.VehicleNumber);
        builder.HasIndex(x => x.Status);

        // Newest-first access paths used by Reprint (newest N, optionally one status) and the date-range lists. Without them every
        // Reprint sorted the whole table (150k rows: p95 ~2.7 s, timeouts under load). Measured on a 150k-row stress DB: the date index
        // alone regresses a Cancelled-status search, the (Status, date) index alone regresses an unfiltered newest-N, so both are kept.
        builder.HasIndex(x => x.FirstWeightDateTimeUtc)
            .IsDescending()
            .HasDatabaseName("IX_WeighTransactions_FirstWeightDateTimeUtc");
        builder.HasIndex(x => new { x.Status, x.FirstWeightDateTimeUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_WeighTransactions_Status_FirstWeightDateTimeUtc");

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Material>()
            .WithMany()
            .HasForeignKey(x => x.MaterialId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Transporter>()
            .WithMany()
            .HasForeignKey(x => x.TransporterId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Driver>()
            .WithMany()
            .HasForeignKey(x => x.DriverId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.OperatorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Metadata.FindNavigation(nameof(WeighTransaction.Remarks))!
            .SetPropertyAccessMode(PropertyAccessMode.Field);

        builder.Metadata.FindNavigation(nameof(WeighTransaction.Snapshots))!
            .SetPropertyAccessMode(PropertyAccessMode.Field);

        builder.Metadata.FindNavigation(nameof(WeighTransaction.PdfLogs))!
            .SetPropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(x => x.Remarks)
            .WithOne()
            .HasForeignKey(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Snapshots)
            .WithOne()
            .HasForeignKey(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.PdfLogs)
            .WithOne()
            .HasForeignKey(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.BagDetail)
            .WithOne()
            .HasForeignKey<WeighTransactionBagDetail>(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(x => x.BagLines)
            .WithOne()
            .HasForeignKey(x => x.WeighTransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Metadata.FindNavigation(nameof(WeighTransaction.BagLines))!
            .SetPropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.VehicleNumber, x.Status })
            .HasDatabaseName("IX_WeighTransactions_Vehicle_Status");

        builder.HasIndex(x => x.VehicleNumber)
            .IsUnique()
            .HasFilter("[Status] = 1")
            .HasDatabaseName("UX_WeighTransactions_OnePendingPerVehicle");
    }
}
