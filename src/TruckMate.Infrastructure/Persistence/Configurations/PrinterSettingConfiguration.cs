using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class PrinterSettingConfiguration : IEntityTypeConfiguration<PrinterSetting>
{
    public void Configure(EntityTypeBuilder<PrinterSetting> builder)
    {
        builder.ToTable("PrinterSettings");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SingletonKey).HasDefaultValue(1).IsRequired();
        builder.HasIndex(x => x.SingletonKey)
            .IsUnique()
            .HasDatabaseName("UX_PrinterSettings_SingletonKey");

        builder.Property(x => x.PrinterName).HasMaxLength(300).IsRequired();
    }
}
