using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class DirectionOptionConfiguration : IEntityTypeConfiguration<DirectionOption>
{
    public void Configure(EntityTypeBuilder<DirectionOption> builder)
    {
        builder.ToTable("DirectionOptions");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(x => x.DisplayDirection)
            .IsRequired()
            .HasMaxLength(10);

        builder.Property(x => x.DirectionType)
            .IsRequired();

        builder.Property(x => x.IsActive)
            .IsRequired();

        // ✅ SEED DATA
        builder.HasData(
            new
            {
                Id = 1,
                DirectionType = DirectionType.GR,
                DisplayDirection = "IN",
                Name = "Supplier",
                IsActive = true
            },
            new
            {
                Id = 2,
                DirectionType = DirectionType.GR,
                DisplayDirection = "IN",
                Name = "Production Return",
                IsActive = true
            },
            new
            {
                Id = 3,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Sub Factories",
                IsActive = true
            },
            new
            {
                Id = 4,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Out Side Factories Return",
                IsActive = true
            },
            new
            {
                Id = 5,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Supplier Return",
                IsActive = true
            },
            new
            {
                Id = 6,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Rework Return",
                IsActive = true
            },
            new
            {
                Id = 7,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Production",
                IsActive = true
            }
        );
    }
}