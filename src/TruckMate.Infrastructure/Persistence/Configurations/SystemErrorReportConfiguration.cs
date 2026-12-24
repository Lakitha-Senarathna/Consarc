using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class SystemErrorReportConfiguration : IEntityTypeConfiguration<SystemErrorReport>
{
    public void Configure(EntityTypeBuilder<SystemErrorReport> builder)
    {
        builder.ToTable("SystemErrorReports");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Title).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Message).HasMaxLength(4000).IsRequired();
        builder.Property(x => x.StackTrace);
        builder.Property(x => x.Source).HasMaxLength(500);

        builder.Property(x => x.Severity).IsRequired();
        builder.Property(x => x.IsResolved).IsRequired();
        builder.Property(x => x.OccurredAtUtc).IsRequired();

        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
    }
}
