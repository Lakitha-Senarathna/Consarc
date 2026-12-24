using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class ErpGatePassSettingsConfiguration : IEntityTypeConfiguration<ErpGatePassSettings>
{
    public void Configure(EntityTypeBuilder<ErpGatePassSettings> builder)
    {
        builder.ToTable("ErpGatePassSettings");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.BaseUrl).HasMaxLength(500);
        builder.Property(x => x.EncryptedApiKey).HasColumnType("nvarchar(max)");
        builder.Property(x => x.ConfigJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(x => x.LastTestMessage).HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(100);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();
    }
}
