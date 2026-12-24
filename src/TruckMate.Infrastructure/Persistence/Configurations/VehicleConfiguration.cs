using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence.Configurations;

public sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.ToTable("Vehicles");

        builder.Ignore(x => x.Id);

        builder.HasKey(x => x.RegistrationNumber);

        builder.Property(x => x.RegistrationNumber)
            .HasColumnName("RegistrationNumber")
            .HasMaxLength(100)
            .IsRequired();

        builder.HasIndex(x => x.RegistrationNumber)
            .IsUnique();

        builder.Property(x => x.TransporterId);

        builder.Property(x => x.DefaultTareWeight)
            .HasColumnType("decimal(18,2)");

        builder.Property(x => x.MinAllowedWeight)
            .HasColumnType("decimal(18,2)")
            .IsRequired();

        builder.Property(x => x.MaxAllowedWeight)
            .HasColumnType("decimal(18,2)")
            .IsRequired();

        builder.Property(x => x.IsActive)
            .IsRequired();

        builder.HasOne<Transporter>()
            .WithMany()
            .HasForeignKey(x => x.TransporterId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}



//using Microsoft.EntityFrameworkCore;
//using Microsoft.EntityFrameworkCore.Metadata.Builders;
//using TruckMate.Domain.Entities;

//namespace TruckMate.Infrastructure.Persistence.Configurations;

//public sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
//{
//    public void Configure(EntityTypeBuilder<Vehicle> builder)
//    {
//        builder.ToTable("Vehicles");

//        builder.HasKey(x => x.Id);

//        builder.Property(x => x.RegistrationNumber)
//            .HasMaxLength(50)
//            .IsRequired();

//        builder.HasIndex(x => x.RegistrationNumber).IsUnique();

//        builder.Property(x => x.TransporterId);
//        builder.Property(x => x.DefaultTareWeight).HasColumnType("decimal(18,2)");
//        builder.Property(x => x.MinAllowedWeight).HasColumnType("decimal(18,2)").IsRequired();
//        builder.Property(x => x.MaxAllowedWeight).HasColumnType("decimal(18,2)").IsRequired();
//        builder.Property(x => x.IsActive).IsRequired();

//        builder.HasOne<Transporter>()
//            .WithMany()
//            .HasForeignKey(x => x.TransporterId)
//            .OnDelete(DeleteBehavior.Restrict);
//    }
//}
