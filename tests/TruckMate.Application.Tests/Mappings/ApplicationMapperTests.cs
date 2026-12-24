using FluentAssertions;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Mappings;

public sealed class ApplicationMapperTests
{
    [Fact]
    public void ToDto_PreservesJobNoAndProvidedLookupNames()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            transactionNumber: "26-01001",
            vehicleNumber: "ABC-123",
            directionType: DirectionType.GR,
            supplierId: 11,
            materialId: 22,
            transporterId: 33,
            driverId: null,
            driverName: "Driver",
            firstWeight: 1200m,
            isManualEntry: true,
            operatorId: 1,
            remarks: null,
            printMode: TicketPrintMode.Split,
            jobNo: "10104901/SF/27/Z1234");

        var dto = transaction.ToDto(
            supplierName: "Supplier One",
            materialName: "Material One",
            transporterName: "Transporter One");

        dto.JobNo.Should().Be("10104901/SF/27/Z1234");
        dto.SupplierName.Should().Be("Supplier One");
        dto.MaterialName.Should().Be("Material One");
        dto.TransporterName.Should().Be("Transporter One");
    }

    [Fact]
    public void ToDto_WithNullJobNo_RemainsNull()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-01002",
            "ABC-124",
            DirectionType.GD,
            11,
            22,
            null,
            null,
            null,
            900m,
            true,
            1,
            null,
            TicketPrintMode.Split,
            jobNo: null);

        transaction.ToDto().JobNo.Should().BeNull();
    }
}
