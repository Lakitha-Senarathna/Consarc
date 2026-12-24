using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class WeightSnapshotConfiguration : IEntityTypeConfiguration<WeightSnapshot>
{
    public void Configure(EntityTypeBuilder<WeightSnapshot> builder)
    {
        builder.ToTable("WeightSnapshots");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.WeighStage).IsRequired();

        builder.Property(x => x.Cam1ImagePath).HasMaxLength(500);
        builder.Property(x => x.Cam2ImagePath).HasMaxLength(500);
        builder.Property(x => x.Cam3ImagePath).HasMaxLength(500);
        builder.Property(x => x.Cam4ImagePath).HasMaxLength(500);
    }
}