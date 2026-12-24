using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class CompanyProfileConfiguration : IEntityTypeConfiguration<CompanyProfile>
{
    public void Configure(EntityTypeBuilder<CompanyProfile> builder)
    {
        builder.ToTable("CompanyProfiles");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.SingletonKey).HasDefaultValue(1).IsRequired();
        builder.HasIndex(x => x.SingletonKey)
            .IsUnique()
            .HasDatabaseName("UX_CompanyProfiles_SingletonKey");

        builder.Property(x => x.Name).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Address).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Contact).HasMaxLength(100);
        builder.Property(x => x.LogoPath).HasMaxLength(500);
        builder.Property(x => x.HeaderText).HasMaxLength(1000);
        builder.Property(x => x.FooterText).HasMaxLength(1000);

        builder.Property(x => x.CreatedAtUtc).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
    }
}
