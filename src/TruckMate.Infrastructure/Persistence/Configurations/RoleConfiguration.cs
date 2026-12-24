using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.RoleName)
            .HasMaxLength(50)
            .IsRequired();

        builder.HasIndex(x => x.RoleName)
            .IsUnique();

        builder.HasData(
            new
            {
                Id = 1,
                RoleName = "SuperAdmin",
                CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedBy = (string?)null,
                LastModifiedAtUtc = (DateTime?)null,
                LastModifiedBy = (string?)null
            },
            new
            {
                Id = 2,
                RoleName = "Admin",
                CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedBy = (string?)null,
                LastModifiedAtUtc = (DateTime?)null,
                LastModifiedBy = (string?)null
            },
            new
            {
                Id = 3,
                RoleName = "Auditor",
                CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedBy = (string?)null,
                LastModifiedAtUtc = (DateTime?)null,
                LastModifiedBy = (string?)null
            },
            new
            {
                Id = 4,
                RoleName = "Operator",
                CreatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedBy = (string?)null,
                LastModifiedAtUtc = (DateTime?)null,
                LastModifiedBy = (string?)null
            }
        );
    }
}