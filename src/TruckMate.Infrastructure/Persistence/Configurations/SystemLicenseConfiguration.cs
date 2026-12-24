using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class SystemLicenseConfiguration : IEntityTypeConfiguration<SystemLicense>
{
    public void Configure(EntityTypeBuilder<SystemLicense> builder)
    {
        builder.ToTable("SystemLicenses");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ExpiryDateUtc).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();

        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
    }
}