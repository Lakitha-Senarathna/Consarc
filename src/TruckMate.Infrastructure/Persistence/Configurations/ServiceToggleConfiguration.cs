using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ServiceToggleConfiguration : IEntityTypeConfiguration<ServiceToggle>
{
    public void Configure(EntityTypeBuilder<ServiceToggle> builder)
    {
        builder.ToTable("ServiceToggles");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Feature).IsRequired();
        builder.Property(x => x.IsEnabled).IsRequired();

        builder.HasIndex(x => x.Feature).IsUnique();
    }
}