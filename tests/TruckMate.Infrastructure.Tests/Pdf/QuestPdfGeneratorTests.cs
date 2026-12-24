using FluentAssertions;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Pdf;

namespace TruckMate.Infrastructure.Tests.Pdf;

public sealed class QuestPdfGeneratorTests
{
    [Fact]
    public async Task GenerateFirstWeightPdf_WithEnrichedLookupNames_ProducesPdf()
    {
        var model = new FirstWeightPdfModel
        {
            CompanyProfile = new CompanyProfileDto
            {
                Name = "TruckMate QA Company",
                Address = "Colombo",
                Contact = "011-0000000"
            },
            Transaction = new WeighTransactionDto
            {
                TransactionNumber = "26-09999",
                VehicleNumber = "QA-1234",
                DirectionType = DirectionType.GR,
                SupplierId = 101,
                SupplierName = "QA SUPPLIER NAME",
                MaterialId = 202,
                MaterialName = "QA MATERIAL NAME",
                TransporterId = 303,
                TransporterName = "QA TRANSPORTER NAME",
                DriverName = "QA DRIVER",
                FirstWeight = 1234m,
                FirstWeightDateTimeUtc = new DateTime(2026, 7, 6, 10, 30, 0),
                PrintMode = TicketPrintMode.Split
            }
        };

        var bytes = await new QuestPdfGenerator().GenerateFirstWeightPdfAsync(model);

        bytes.Should().NotBeEmpty();
        bytes.Take(4).Should().Equal("%PDF"u8.ToArray());

        var qaOutputPath = Environment.GetEnvironmentVariable("TRUCKMATE_QA_PDF_OUTPUT");
        if (!string.IsNullOrWhiteSpace(qaOutputPath))
        {
            var directory = Path.GetDirectoryName(qaOutputPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            await File.WriteAllBytesAsync(qaOutputPath, bytes);
        }
    }
}
