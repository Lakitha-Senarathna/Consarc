using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class HardwareLogConfiguration : IEntityTypeConfiguration<HardwareLog>
{
    public void Configure(EntityTypeBuilder<HardwareLog> builder)
    {
        builder.ToTable("HardwareLogs");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.DeviceType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ActionType).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(1000);
    }
}