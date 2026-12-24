using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class MaterialConfiguration : IEntityTypeConfiguration<Material>
{
    public void Configure(EntityTypeBuilder<Material> builder)
    {
        builder.ToTable("Materials");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Code).HasMaxLength(50).IsRequired();
        builder.Property(x => x.NormalizedCode).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(200).IsRequired();
        builder.Property(x => x.MaterialType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Source).IsRequired();
        builder.Property(x => x.ExternalId).HasMaxLength(100);
        builder.Property(x => x.ConflictStatus).IsRequired();
        builder.Property(x => x.IsErpManaged).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();

        builder.HasIndex(x => x.Name).IsUnique();
        builder.HasIndex(x => x.NormalizedCode)
            .IsUnique()
            .HasDatabaseName("UX_Materials_NormalizedCode");
    }
}
