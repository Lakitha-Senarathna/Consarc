using FluentAssertions;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Pdf;

namespace TruckMate.Infrastructure.Tests.Pdf;

public sealed class ReportPdfLayoutAndContentTests
{
    [Theory]
    [InlineData("9,999.999")]
    [InlineData("10,000.000")]
    [InlineData("125,000.000")]
    public void ThreeDecimalColumns_AreWideEnoughForLargeWeights_SoNumbersDoNotWrapMidValue(string text)
    {
        ReportPdfLayout.RequiredNumericCellWidth(text).Should().BeLessThanOrEqualTo(ReportPdfLayout.BagDeduction);
        ReportPdfLayout.RequiredNumericCellWidth(text).Should().BeLessThanOrEqualTo(ReportPdfLayout.QualityDeduction);
        ReportPdfLayout.RequiredNumericCellWidth(text).Should().BeLessThanOrEqualTo(ReportPdfLayout.FinalNet);
    }

    [Theory]
    [InlineData("9,999")]
    [InlineData("10,000")]
    [InlineData("125,000")]
    public void WholeKilogramColumns_AreWideEnoughForLargeWeights(string text)
    {
        var required = ReportPdfLayout.RequiredNumericCellWidth(text);

        required.Should().BeLessThanOrEqualTo(ReportPdfLayout.FirstWeight);
        required.Should().BeLessThanOrEqualTo(ReportPdfLayout.SecondWeight);
        required.Should().BeLessThanOrEqualTo(ReportPdfLayout.ScaleNet);
    }

    [Fact]
    public void BagUnitColumn_FitsTypicalGramValues()
    {
        ReportPdfLayout.RequiredNumericCellWidth("1,250.000").Should().BeLessThanOrEqualTo(ReportPdfLayout.BagUnit);
    }

    [Fact]
    public void FixedColumns_LeaveRoomForSupplierAndMaterialOnTheSamePage()
    {
        const float minimumRelativeColumn = 60f;

        (ReportPdfLayout.FixedColumnsTotal + (2 * minimumRelativeColumn)).Should().BeLessThanOrEqualTo(ReportPdfLayout.UsableWidth);
    }

    [Fact]
    public async Task ReportPdf_WithLargeWeights_IsGenerated()
    {
        var items = new[]
        {
            Large("26-00001", 125000m, 3000m, 122000m, 2000m, 120000m),
            Large("26-00002", 10000m, 0m, 10000m, 0m, 10000m),
            Large("26-00003", 9999.999m, 20m, 9979.999m, 19.6m, 9960.399m)
        };

        var bytes = await new QuestPdfGenerator().GenerateTransactionReportPdfAsync(new TransactionReportPdfModel
        {
            DocumentTitle = "Transaction Report",
            DocumentNumber = "R-1",
            CompanyName = "TruckMate QA Company",
            GeneratedOnLocal = new DateTime(2026, 7, 22, 10, 0, 0),
            TotalRecords = items.Length,
            CompletedCount = items.Length,
            TotalScaleNetWeight = items.Sum(x => x.ScaleNetWeightKg ?? 0m),
            TotalBagDeduction = items.Sum(x => x.BagDeductionKg ?? 0m),
            TotalFinalNetWeight = items.Sum(x => x.FinalNetWeightKg ?? 0m),
            Items = items
        });

        bytes.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task ReportPdf_WithTransactionSnapshotThumbnail_IsGenerated()
    {
        // Minimal valid 1x1 PNG so QuestPDF decodes and embeds it in the Snap column.
        var tinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var tempPath = Path.Combine(Path.GetTempPath(), $"tm-snap-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(tempPath, tinyPng);

        try
        {
            var tx = Large("26-00004", 15000m, 0m, 14000m, 0m, 14000m);
            var withSnap = new WeighTransactionDto
            {
                TransactionNumber = tx.TransactionNumber,
                VehicleNumber = tx.VehicleNumber,
                DirectionType = tx.DirectionType,
                Status = tx.Status,
                SupplierName = tx.SupplierName,
                MaterialName = tx.MaterialName,
                FirstWeight = tx.FirstWeight,
                SecondWeight = tx.SecondWeight,
                FirstWeightDateTimeUtc = tx.FirstWeightDateTimeUtc,
                NetWeight = tx.NetWeight,
                ScaleNetWeightKg = tx.ScaleNetWeightKg,
                BagDeductionKg = tx.BagDeductionKg,
                NetAfterBagDeductionKg = tx.NetAfterBagDeductionKg,
                QualityDeductionKg = tx.QualityDeductionKg,
                FinalNetWeightKg = tx.FinalNetWeightKg,
                Snapshots = new[]
                {
                    new WeightSnapshotDto
                    {
                        Id = 1,
                        WeighStage = WeighStage.FirstWeight,
                        Cam1ImagePath = tempPath
                    }
                }
            };

            var bytes = await new QuestPdfGenerator().GenerateTransactionReportPdfAsync(new TransactionReportPdfModel
            {
                DocumentTitle = "Transaction Report",
                DocumentNumber = "R-2",
                CompanyName = "TruckMate QA Company",
                GeneratedOnLocal = new DateTime(2026, 12, 28, 8, 15, 0),
                TotalRecords = 1,
                CompletedCount = 1,
                TotalScaleNetWeight = withSnap.ScaleNetWeightKg ?? 0m,
                TotalFinalNetWeight = withSnap.FinalNetWeightKg ?? 0m,
                Items = new[] { withSnap }
            });

            bytes.Take(4).Should().Equal("%PDF"u8.ToArray());
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task FinalPdf_ForMultiBagTransactionWithQuality_IsGenerated()
    {
        var transaction = new WeighTransactionDto
        {
            TransactionNumber = "26-00010",
            VehicleNumber = "WP CA-1234",
            DirectionType = DirectionType.GR,
            Status = TransactionStatus.Completed,
            SupplierId = 1,
            SupplierName = "QA SUPPLIER",
            MaterialId = 2,
            MaterialName = "QA MATERIAL",
            PurchaseOrderNumber = "PO-1",
            BagCount = 150,
            BagLines = new[]
            {
                new TransactionBagLineDto(1, "JUTE", "Jute", 100, 100m, 10m, true),
                new TransactionBagLineDto(2, "POLY", "Poly", 50, 200m, 10m, false)
            },
            FirstWeight = 14500m,
            SecondWeight = 13500m,
            FirstWeightDateTimeUtc = new DateTime(2026, 7, 22, 10, 0, 0),
            SecondWeightDateTimeUtc = new DateTime(2026, 7, 22, 10, 40, 0),
            NetWeight = 1000m,
            ScaleNetWeightKg = 1000m,
            BagDeductionKg = 20m,
            NetAfterBagDeductionKg = 980m,
            QualityDeductionMode = QualityDeductionMode.Percentage,
            QualityDeductionPercentage = 2m,
            QualityDeductionKg = 19.6m,
            FinalNetWeightKg = 960.4m
        };

        var bytes = await new QuestPdfGenerator().GenerateFinalWeightPdfAsync(new FinalWeightPdfModel
        {
            CompanyProfile = new CompanyProfileDto { Name = "TruckMate QA Company", Address = "Colombo" },
            Transaction = transaction
        });

        bytes.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    private static WeighTransactionDto Large(
        string number,
        decimal first,
        decimal bagDeduction,
        decimal afterBags,
        decimal quality,
        decimal final)
    {
        return new WeighTransactionDto
        {
            TransactionNumber = number,
            VehicleNumber = "WP CA-1234",
            DirectionType = DirectionType.GR,
            Status = TransactionStatus.Completed,
            SupplierName = "QA SUPPLIER",
            MaterialName = "QA MATERIAL",
            FirstWeight = first,
            SecondWeight = 1000m,
            FirstWeightDateTimeUtc = new DateTime(2026, 7, 22, 10, 0, 0),
            NetWeight = first - 1000m,
            ScaleNetWeightKg = afterBags + bagDeduction,
            BagDeductionKg = bagDeduction,
            NetAfterBagDeductionKg = afterBags,
            QualityDeductionKg = quality,
            FinalNetWeightKg = final
        };
    }
}
