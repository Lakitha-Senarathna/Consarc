using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class CameraSettingConfiguration : IEntityTypeConfiguration<CameraSetting>
{
    public void Configure(EntityTypeBuilder<CameraSetting> builder)
    {
        builder.ToTable("CameraSettings");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.CameraName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.StreamUrl).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.CaptureOnSave).IsRequired();
        builder.Property(x => x.CameraOrder).IsRequired();

        builder.HasIndex(x => x.CameraOrder).IsUnique();
    }
}