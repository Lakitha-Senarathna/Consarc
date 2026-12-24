using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class PdfLogConfiguration : IEntityTypeConfiguration<PdfLog>
{
    public void Configure(EntityTypeBuilder<PdfLog> builder)
    {
        builder.ToTable("PdfLogs");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.FilePath).HasMaxLength(500).IsRequired();
        builder.Property(x => x.VersionType).IsRequired();
    }
}