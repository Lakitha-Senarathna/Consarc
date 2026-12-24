using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class IndicatorSettingConfiguration : IEntityTypeConfiguration<IndicatorSetting>
{
    public void Configure(EntityTypeBuilder<IndicatorSetting> builder)
    {
        builder.ToTable("IndicatorSettings");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SingletonKey).HasDefaultValue(1).IsRequired();
        builder.HasIndex(x => x.SingletonKey)
            .IsUnique()
            .HasDatabaseName("UX_IndicatorSettings_SingletonKey");

        builder.Property(x => x.IndicatorType).IsRequired();
        builder.Property(x => x.CommunicationMode).IsRequired();
        builder.Property(x => x.ProtocolProfile).IsRequired();

        builder.Property(x => x.SerialPortName).HasMaxLength(50);
        builder.Property(x => x.Parity).HasMaxLength(20);
        builder.Property(x => x.StopBits).HasMaxLength(20);
        builder.Property(x => x.IpAddress).HasMaxLength(100);

        builder.Property(x => x.StableHoldMilliseconds).HasDefaultValue(2000);
        builder.Property(x => x.ReadTimeoutMilliseconds).HasDefaultValue(500);
        builder.Property(x => x.MaxReadingAgeMilliseconds).HasDefaultValue(3000);
        builder.Property(x => x.ReconnectDelayMilliseconds).HasDefaultValue(3000);
        builder.Property(x => x.MinAllowedWeight).HasColumnType("decimal(18,2)");
        builder.Property(x => x.MaxAllowedWeight).HasColumnType("decimal(18,2)");
    }
}



//using Microsoft.EntityFrameworkCore;
//using Microsoft.EntityFrameworkCore.Metadata.Builders;
//using TruckMate.Domain.Entities;

//namespace TruckMate.Infrastructure.Persistence.Configurations;

//public sealed class IndicatorSettingConfiguration : IEntityTypeConfiguration<IndicatorSetting>
//{
//    public void Configure(EntityTypeBuilder<IndicatorSetting> builder)
//    {
//        builder.ToTable("IndicatorSettings");

//        builder.HasKey(x => x.Id);

//        builder.Property(x => x.ConnectionType).IsRequired();
//        builder.Property(x => x.IpAddress).HasMaxLength(100);
//        builder.Property(x => x.PortName).HasMaxLength(50);
//        builder.Property(x => x.StringFormat).HasMaxLength(500).IsRequired();
//        builder.Property(x => x.StabilityToleranceKg).HasColumnType("decimal(18,2)").IsRequired();
//        builder.Property(x => x.StabilityDurationSeconds).IsRequired();
//    }
//}
