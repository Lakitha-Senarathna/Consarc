using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class SuperAdminAccessStateConfiguration : IEntityTypeConfiguration<SuperAdminAccessState>
{
    public void Configure(EntityTypeBuilder<SuperAdminAccessState> builder)
    {
        builder.ToTable("SuperAdminAccessStates");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.FailedAttempts).IsRequired();
        builder.Property(x => x.LockedUntilUtc);

        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
    }
}