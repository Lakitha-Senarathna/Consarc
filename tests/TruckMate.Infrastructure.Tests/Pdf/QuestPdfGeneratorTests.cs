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

    [Fact]
    public async Task GenerateFirstAndFinalTickets_WithCompanyOnlyAndFullTicketFields_ProduceValidPdfs()
    {
        var generator = new QuestPdfGenerator();
        var tx = new WeighTransactionDto
        {
            TransactionNumber = "26-00024",
            VehicleNumber = "LK-04",
            DirectionType = DirectionType.GR,
            DirectionOptionName = "DIRECT IMPORT PURCHASING",
            Status = TransactionStatus.Completed,
            SupplierId = 1,
            SupplierName = "TEST",
            MaterialId = 1,
            MaterialName = "TEST",
            TransporterName = "QQQ",
            DriverName = "AAA",
            OperatorName = "TEST1",
            FirstWeight = 50m,
            SecondWeight = 50m,
            NetWeight = 0m,
            FirstWeightDateTimeUtc = new DateTime(2026, 7, 15, 11, 42, 0),
            SecondWeightDateTimeUtc = new DateTime(2026, 7, 20, 15, 43, 0),
            Remarks = new[]
            {
                new TransactionRemarkDto { Id = 1, Text = "First note", IsInitial = true },
                new TransactionRemarkDto { Id = 2, Text = "Second note", IsInitial = false }
            }
        };

        // Company without address or contact renders just the company name.
        var companyOnly = new CompanyProfileDto { Name = "COMPANY", Address = "", Contact = null };

        var firstBytes = await generator.GenerateFirstWeightPdfAsync(new FirstWeightPdfModel
        {
            CompanyProfile = companyOnly,
            Transaction = tx
        });

        var finalBytes = await generator.GenerateFinalWeightPdfAsync(new FinalWeightPdfModel
        {
            CompanyProfile = new CompanyProfileDto { Name = "COMPANY", Address = "Colombo", Contact = "011-799 9777" },
            Transaction = tx
        });

        firstBytes.Take(4).Should().Equal("%PDF"u8.ToArray());
        finalBytes.Take(4).Should().Equal("%PDF"u8.ToArray());
    }
}
