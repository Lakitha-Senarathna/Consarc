using System;
using System.IO;
using System.Linq;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.DTOs.Reports;

namespace TruckMate.Infrastructure.Pdf;

public sealed class QuestPdfGenerator : IPdfGenerator
{

    

    public QuestPdfGenerator()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public Task<byte[]> GenerateFirstWeightPdfAsync(
        FirstWeightPdfModel model,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hasImages = HasImages(model.SnapshotPaths);

            return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(Cm(21.5f), hasImages ? Cm(17.5f) : Cm(13.8f));
                    page.Margin(8);
                    page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Arial"));

                    page.Content().Element(c => ComposeFirstWeightTicket(c, model, hasImages));
                });
            }).GeneratePdf();
        }, cancellationToken);
    }

    public Task<byte[]> GenerateFinalWeightPdfAsync(
        FinalWeightPdfModel model,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hasImages = HasImages(model.SnapshotPaths);

            return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(Cm(21.5f), hasImages ? Cm(18.5f) : Cm(13.8f));
                    page.Margin(8);
                    page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Arial"));

                    page.Content().Element(c => ComposeFinalWeightTicket(c, model, hasImages));
                });
            }).GeneratePdf();
        }, cancellationToken);
    }

    public Task<byte[]> GenerateTransactionReportPdfAsync(
    TransactionReportPdfModel model,
    CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(20);
                    page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Arial"));

                    page.Header().Element(c => ComposeReportHeader(c, model));
                    page.Content().Element(c => ComposeReportContent(c, model));
                    page.Footer().Element(c => ComposeReportFooter(c));
                });
            }).GeneratePdf();
        }, cancellationToken);
    }

    // =========================================================
    // FIRST WEIGHT TICKET
    // =========================================================

    private void ComposeFirstWeightTicket(
        IContainer container,
        FirstWeightPdfModel model,
        bool hasImages)
    {
        var tx = model.Transaction;

        container.Column(column =>
        {
            column.Spacing(4);

            column.Item().Element(c => ComposeCompactTicketHeader(
                c,
                model.CompanyProfile.Name,
                model.CompanyProfile.Address,
                model.CompanyProfile.Contact,
                FormatDirection(tx.DirectionType.ToString())));

            column.Item().PaddingTop(2).Row(row =>
            {
                row.RelativeItem().Element(c => ComposeFirstTicketLeftBlock(c, model));
                row.ConstantItem(20);
                row.RelativeItem().Element(c => ComposeFirstTicketRightBlock(c, model));
            });

            column.Item().PaddingTop(4).Element(c => ComposeFirstWeightValueBlock(c, tx.FirstWeight));

            if (hasImages)
                column.Item().PaddingTop(4).Element(c => ComposeCompactTicketImages(c, model.SnapshotPaths));

            column.Item().PaddingTop(6).Element(ComposeCompactSignatures);
            column.Item().PaddingTop(4).Element(ComposeCompactFooter);
        });
    }

    private void ComposeFirstTicketLeftBlock(IContainer container, FirstWeightPdfModel model)
    {
        var tx = model.Transaction;
        var remarks = BuildRemarks(tx);

        container.Column(column =>
        {
            column.Spacing(3);

            CompactField(column, "Transaction No", tx.TransactionNumber);
            CompactField(column, "Supplier", LookupDisplayName(tx.SupplierName, tx.SupplierId));
            CompactField(column, "Vehicle No", tx.VehicleNumber);
            CompactField(column, "Material", LookupDisplayName(tx.MaterialName, tx.MaterialId));
            CompactField(column, "Remark", remarks);
        });
    }

    private void ComposeFirstTicketRightBlock(IContainer container, FirstWeightPdfModel model)
    {
        var tx = model.Transaction;

        container.Column(column =>
        {
            column.Spacing(3);

            CompactField(column, "Transporter", OptionalDisplayName(tx.TransporterName));
            CompactField(column, "Driver", tx.DriverName ?? "-");
            CompactField(column, "Date/Time in", PdfDateTimeFormatter.FormatDateTime(tx.FirstWeightDateTimeUtc));
            CompactField(column, "Date/Time out", "-");
        });
    }

    private void ComposeFirstWeightValueBlock(IContainer container, decimal firstWeight)
    {
        container.AlignCenter().Row(row =>
        {
            row.ConstantItem(110).AlignRight().Text(text =>
            {
                text.Span("1").Bold().FontSize(14);
                text.Span("st").Superscript().FontSize(9);
                text.Span(" weight").Bold().FontSize(14);
            });

            row.ConstantItem(20);

            row.ConstantItem(120).AlignLeft().Text(text =>
            {
                text.Span(": ").Bold().FontSize(14);
                text.Span(FormatWeight(firstWeight)).Bold().FontSize(14);
            });
        });
    }

    // =========================================================
    // FINAL WEIGHT TICKET
    // =========================================================

    private void ComposeFinalWeightTicket(
        IContainer container,
        FinalWeightPdfModel model,
        bool hasImages)
    {
        var tx = model.Transaction;

        container.Column(column =>
        {
            column.Spacing(4);

            column.Item().Element(c => ComposeCompactTicketHeader(
                c,
                model.CompanyProfile.Name,
                model.CompanyProfile.Address,
                model.CompanyProfile.Contact,
                FormatDirection(tx.DirectionType.ToString())));

            column.Item().PaddingTop(2).Row(row =>
            {
                row.RelativeItem().Element(c => ComposeFinalTicketLeftBlock(c, model));
                row.ConstantItem(20);
                row.RelativeItem().Element(c => ComposeFinalTicketRightBlock(c, model));
            });

            column.Item().PaddingTop(4).Element(c =>
                ComposeFinalWeightValueBlock(
                    c,
                    tx.FirstWeight,
                    tx.SecondWeight ?? 0,
                    tx.ScaleNetWeightDisplay,
                    tx.BagDeductionDisplay,
                    tx.NetAfterBagDeductionKg ?? tx.ScaleNetWeightDisplay - tx.BagDeductionDisplay,
                    tx.QualityDeductionKg,
                    tx.FinalNetWeightDisplay));

            if (hasImages)
                column.Item().PaddingTop(4).Element(c => ComposeCompactTicketImages(c, model.SnapshotPaths));

            column.Item().PaddingTop(6).Element(ComposeCompactSignatures);
            column.Item().PaddingTop(4).Element(ComposeCompactFooter);
        });
    }

    private void ComposeFinalTicketLeftBlock(IContainer container, FinalWeightPdfModel model)
    {
        var tx = model.Transaction;
        var remarks = BuildRemarks(tx);

        container.Column(column =>
        {
            column.Spacing(3);

            CompactField(column, "Transaction No", tx.TransactionNumber);
            CompactField(column, "PO Number", tx.PurchaseOrderNumber ?? "-");
            CompactField(column, "Supplier", LookupDisplayName(tx.SupplierName, tx.SupplierId));
            CompactField(column, "Vehicle No", tx.VehicleNumber);
            CompactField(column, "Material", LookupDisplayName(tx.MaterialName, tx.MaterialId));
            CompactField(column, "Remark", remarks);
        });
    }

    private void ComposeFinalTicketRightBlock(IContainer container, FinalWeightPdfModel model)
    {
        var tx = model.Transaction;

        container.Column(column =>
        {
            column.Spacing(3);

            CompactField(column, "Transporter", OptionalDisplayName(tx.TransporterName));
            CompactField(column, "Driver", tx.DriverName ?? "-");
            CompactField(column, "Bag Count", tx.BagCount?.ToString("N0") ?? "-");
            if (tx.BagLines.Count > 0)
                CompactField(column, "Bag Types", string.Join(", ", tx.BagLines.Select(x => $"{x.BagName} x{x.Count}")));
            CompactField(column, "Date/Time in", PdfDateTimeFormatter.FormatDateTime(tx.FirstWeightDateTimeUtc));
            CompactField(column, "Date/Time out", PdfDateTimeFormatter.FormatDateTime(tx.SecondWeightDateTimeUtc));
        });
    }

    private void ComposeFinalWeightValueBlock(
        IContainer container,
        decimal firstWeight,
        decimal secondWeight,
        decimal scaleNetWeight,
        decimal bagDeduction,
        decimal netAfterBags,
        decimal qualityDeduction,
        decimal finalNetWeight)
    {
        container.AlignCenter().Column(column =>
        {
            column.Spacing(4);

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text(text =>
                {
                    text.Span("1").Bold().FontSize(14);
                    text.Span("st").Superscript().FontSize(9);
                    text.Span(" weight").Bold().FontSize(14);
                });

                row.ConstantItem(20);

                row.ConstantItem(120).AlignLeft().Text(text =>
                {
                    text.Span(": ").Bold().FontSize(14);
                    text.Span(FormatWeight(firstWeight)).Bold().FontSize(14);
                });
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text(text =>
                {
                    text.Span("2").Bold().FontSize(14);
                    text.Span("nd").Superscript().FontSize(9);
                    text.Span(" weight").Bold().FontSize(14);
                });

                row.ConstantItem(20);

                row.ConstantItem(120).AlignLeft().Text(text =>
                {
                    text.Span(": ").Bold().FontSize(14);
                    text.Span(FormatWeight(secondWeight)).Bold().FontSize(14);
                });
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text(text =>
                {
                    text.Span("Scale net").Bold().FontSize(14);
                });

                row.ConstantItem(20);

                row.ConstantItem(120).AlignLeft().Text(text =>
                {
                    text.Span(": ").Bold().FontSize(14);
                    text.Span(FormatWeight(scaleNetWeight)).Bold().FontSize(14);
                });
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text(text =>
                {
                    text.Span("Bag deduction").Bold().FontSize(12);
                });

                row.ConstantItem(20);

                row.ConstantItem(120).AlignLeft().Text(text =>
                {
                    text.Span(": ").Bold().FontSize(12);
                    text.Span($"{bagDeduction:N3} kg").Bold().FontSize(12);
                });
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text("After bags").FontSize(11);
                row.ConstantItem(20);
                row.ConstantItem(120).AlignLeft().Text($": {netAfterBags:N3} kg").FontSize(11);
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text("Quality deduction").FontSize(11);
                row.ConstantItem(20);
                row.ConstantItem(120).AlignLeft().Text($": {qualityDeduction:N3} kg").FontSize(11);
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(110).AlignRight().Text(text =>
                {
                    text.Span("Final net").Bold().FontSize(14);
                });

                row.ConstantItem(20);

                row.ConstantItem(120).AlignLeft().Text(text =>
                {
                    text.Span(": ").Bold().FontSize(14);
                    text.Span($"{finalNetWeight:N3} kg").Bold().FontSize(14);
                });
            });
        });
    }

    // =========================================================
    // SHARED TICKET HELPERS
    // =========================================================

    private void ComposeCompactTicketHeader(
        IContainer container,
        string companyName,
        string companyAddress,
        string? companyContact,
        string directionText)
    {
        container.Column(column =>
        {
            column.Item().Text(text =>
            {
                text.Span(companyName ?? string.Empty).Bold().FontSize(16);
            });

            column.Item().Text(text =>
            {
                text.Span(companyAddress ?? string.Empty).FontSize(9);
            });

            column.Item().Text(text =>
            {
                text.Span(companyContact ?? string.Empty).FontSize(8);
            });

            column.Item().PaddingTop(2).LineHorizontal(1);

            column.Item().AlignRight().Text(text =>
            {
                text.Span(directionText).FontSize(10);
            });
        });
    }

    private void CompactField(ColumnDescriptor column, string label, string value)
    {
        column.Item().Text(text =>
        {
            text.Span(label).FontSize(9);
            text.Span("      : ").FontSize(9);
            text.Span(value ?? string.Empty).FontSize(9);
        });
    }

    private void ComposeCompactTicketImages(IContainer container, IReadOnlyCollection<string> snapshotPaths)
    {
        var validImages = snapshotPaths
            .Where(x => !string.IsNullOrWhiteSpace(x) && File.Exists(x))
            .Take(4)
            .ToList();

        if (validImages.Count == 0)
            return;

        container.Border(1).Padding(4).Column(column =>
        {
            column.Item().Text(text =>
            {
                text.Span("Camera Images").SemiBold().FontSize(8);
            });

            column.Item().PaddingTop(3).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                foreach (var imagePath in validImages)
                {
                    table.Cell()
                        .Padding(2)
                        .Height(Cm(2.8f))
                        .Border(1)
                        .Element(c => c.Image(imagePath).FitArea());
                }
            });
        });
    }

    private void ComposeCompactSignatures(IContainer container)
    {
        container.Row(row =>
        {
            CompactSignatureBox(row.RelativeItem(), "Operator");
            row.ConstantItem(15);
            CompactSignatureBox(row.RelativeItem(), "Driver/Supplier");
            row.ConstantItem(15);
            CompactSignatureBox(row.RelativeItem(), "Security");
        });
    }

    private void CompactSignatureBox(IContainer container, string title)
    {
        container.Column(column =>
        {
            column.Item().Height(18);
            column.Item().AlignCenter().Text(text =>
            {
                text.Span("..............").Bold().FontSize(11);
            });
            column.Item().AlignCenter().Text(text =>
            {
                text.Span(title).FontSize(8);
            });
        });
    }

    private void ComposeCompactFooter(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem().AlignLeft().Text(text =>
            {
                text.Span("design by: Research & development Unit Hayleys Aventura Pvt Ltd.").FontSize(7);
            });

            row.RelativeItem().AlignRight().Text(text =>
            {
                text.Span("Contact: 034xxxxxxx").FontSize(7);
            });
        });
    }

    private static bool HasImages(IReadOnlyCollection<string> snapshotPaths)
    {
        return snapshotPaths.Any(x => !string.IsNullOrWhiteSpace(x) && File.Exists(x));
    }

    //private static string BuildRemarks(dynamic tx)
    //{
    //    return string.Join(" | ",
    //        tx.Remarks
    //            .Select((Func<dynamic, string>)(x => x.Text))
    //            .Where((Func<string, bool>)(x => !string.IsNullOrWhiteSpace(x))));
    //}

    private static string BuildRemarks(TruckMate.Application.DTOs.Transactions.WeighTransactionDto tx)
    {
        if (tx.Remarks is null || tx.Remarks.Count == 0)
            return string.Empty;

        return string.Join(" | ",
            tx.Remarks
                .Select(x => x.Text)
                .Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    // =========================================================
    // REPORT PDF
    // =========================================================

    private void ComposeReportHeader(IContainer container, TransactionReportPdfModel model)
    {
        var logoPath = GetExistingLogoPath(model.LogoPath);

        container.Column(column =>
        {
            column.Spacing(8);

            column.Item().Row(row =>
            {
                row.ConstantItem(95)
                    .Height(55)
                    .Border(1)
                    .BorderColor(Colors.Grey.Lighten2)
                    .Padding(5)
                    .AlignCenter()
                    .AlignMiddle()
                    .Element(c =>
                    {
                        if (logoPath is not null)
                            c.Image(logoPath).FitArea();
                    });

                row.RelativeItem()
                    .PaddingLeft(12)
                    .Column(col =>
                    {
                        col.Item()
                            .Text(model.CompanyName ?? "TruckMate")
                            .Bold()
                            .FontSize(16)
                            .FontColor(Colors.Green.Darken3);

                        if (!string.IsNullOrWhiteSpace(model.CompanyAddress))
                        {
                            col.Item()
                                .PaddingTop(2)
                                .Text(model.CompanyAddress)
                                .FontSize(8)
                                .FontColor(Colors.Grey.Darken2);
                        }

                        if (!string.IsNullOrWhiteSpace(model.CompanyContact))
                        {
                            col.Item()
                                .Text(model.CompanyContact)
                                .FontSize(8)
                                .FontColor(Colors.Grey.Darken2);
                        }

                        col.Item()
                            .PaddingTop(5)
                            .Text("Weighbridge Transaction Report")
                            .FontSize(10)
                            .SemiBold()
                            .FontColor(Colors.Grey.Darken3);
                    });

                row.ConstantItem(230)
                    .Border(1)
                    .BorderColor(Colors.Grey.Lighten2)
                    .Background(Colors.Grey.Lighten5)
                    .Padding(10)
                    .Column(col =>
                    {
                        col.Item()
                            .Text(model.DocumentTitle)
                            .Bold()
                            .FontSize(12)
                            .FontColor(Colors.Grey.Darken4);

                        col.Item()
                            .PaddingTop(3)
                            .Text($"Document No : {model.DocumentNumber}")
                            .FontSize(8);

                        col.Item()
                            .Text($"Generated On : {model.GeneratedOnLocal:dd-MM-yyyy HH:mm}")
                            .FontSize(8);
                    });
            });

            column.Item()
                .Border(1)
                .BorderColor(Colors.Grey.Lighten2)
                .Background(Colors.Grey.Lighten5)
                .Padding(7)
                .Column(col =>
                {
                    col.Item()
                        .Text("Applied Filters")
                        .Bold()
                        .FontSize(8)
                        .FontColor(Colors.Grey.Darken3);

                    col.Item()
                        .PaddingTop(2)
                        .Text(string.IsNullOrWhiteSpace(model.FilterSummary)
                            ? "No filters applied"
                            : model.FilterSummary)
                        .FontSize(8)
                        .FontColor(Colors.Grey.Darken2);
                });

            column.Item().Element(c => ComposeReportSummary(c, model));
        });
    }

    private void ComposeReportSummary(IContainer container, TransactionReportPdfModel model)
    {
        container.Row(row =>
        {
            AddSummaryCard(row.RelativeItem(), "Total Transactions", model.TotalRecords.ToString("N0"));
            row.ConstantItem(6);

            AddSummaryCard(row.RelativeItem(), "Pending", model.PendingCount.ToString("N0"));
            row.ConstantItem(6);

            AddSummaryCard(row.RelativeItem(), "Completed", model.CompletedCount.ToString("N0"));
            row.ConstantItem(6);

            AddSummaryCard(row.RelativeItem(), "Cancelled", model.CancelledCount.ToString("N0"));
            row.ConstantItem(6);

            AddSummaryCard(row.RelativeItem(), "Scale Net", $"{FormatWeight(model.TotalScaleNetWeight)} kg");
            row.ConstantItem(6);

            AddSummaryCard(row.RelativeItem(), "Bag Deduction", $"{model.TotalBagDeduction:N3} kg");
            row.ConstantItem(6);

            AddSummaryCard(row.RelativeItem(), "Final Net", $"{model.TotalFinalNetWeight:N3} kg");
        });
    }

    private void AddSummaryCard(IContainer container, string title, string value)
    {
        container
            .Border(1)
            .BorderColor(Colors.Grey.Lighten2)
            .Background(Colors.White)
            .Padding(7)
            .Column(col =>
            {
                col.Item()
                    .Text(title)
                    .FontSize(7)
                    .FontColor(Colors.Grey.Darken2);

                col.Item()
                    .PaddingTop(2)
                    .Text(value)
                    .Bold()
                    .FontSize(11)
                    .FontColor(Colors.Green.Darken3);
            });
    }

    private void ComposeReportContent(IContainer container, TransactionReportPdfModel model)
    {
        container.PaddingTop(10).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(ReportPdfLayout.No);
                columns.ConstantColumn(ReportPdfLayout.Ticket);
                columns.ConstantColumn(ReportPdfLayout.Date);
                columns.ConstantColumn(ReportPdfLayout.Vehicle);
                columns.ConstantColumn(ReportPdfLayout.Snapshot);
                columns.ConstantColumn(ReportPdfLayout.PurchaseOrder);
                columns.ConstantColumn(ReportPdfLayout.Direction);
                columns.ConstantColumn(ReportPdfLayout.Type);
                columns.RelativeColumn(1);   // Supplier
                columns.RelativeColumn(1);   // Material
                columns.ConstantColumn(ReportPdfLayout.FirstWeight);
                columns.ConstantColumn(ReportPdfLayout.SecondWeight);
                columns.ConstantColumn(ReportPdfLayout.Bags);
                columns.ConstantColumn(ReportPdfLayout.BagUnit);
                columns.ConstantColumn(ReportPdfLayout.BagDeduction);
                columns.ConstantColumn(ReportPdfLayout.ScaleNet);
                columns.ConstantColumn(ReportPdfLayout.QualityDeduction);
                columns.ConstantColumn(ReportPdfLayout.FinalNet);
                columns.ConstantColumn(ReportPdfLayout.Status);
            });

            table.Header(header =>
            {
                HeaderCell(header.Cell(), "No");
                HeaderCell(header.Cell(), "Ticket");
                HeaderCell(header.Cell(), "Date");
                HeaderCell(header.Cell(), "Vehicle");
                HeaderCell(header.Cell(), "Snap");
                HeaderCell(header.Cell(), "PO");
                HeaderCell(header.Cell(), "Dir");
                HeaderCell(header.Cell(), "Type");
                HeaderCell(header.Cell(), "Supplier");
                HeaderCell(header.Cell(), "Material");
                HeaderCell(header.Cell(), "1st kg", alignRight: true);
                HeaderCell(header.Cell(), "2nd kg", alignRight: true);
                HeaderCell(header.Cell(), "Bags", alignRight: true);
                HeaderCell(header.Cell(), "Bag g", alignRight: true);
                HeaderCell(header.Cell(), "Ded kg", alignRight: true);
                HeaderCell(header.Cell(), "Scale kg", alignRight: true);
                HeaderCell(header.Cell(), "Q Ded kg", alignRight: true);
                HeaderCell(header.Cell(), "Final kg", alignRight: true);
                HeaderCell(header.Cell(), "Status");
            });

            var index = 1;

            foreach (var item in model.Items)
            {
                var background = index % 2 == 0
                    ? Colors.Grey.Lighten5
                    : Colors.White;

                BodyCell(table, index.ToString("N0"), background);
                BodyCell(table, item.TransactionNumber, background);
                BodyCell(table, FormatDate(GetDateTime(item, "FirstWeightDateTimeUtc", "FirstWeightAt", "CreatedAt")), background);
                BodyCell(table, item.VehicleNumber, background);
                SnapshotCell(table, GetReportSnapshotPath(item), background);
                BodyCell(table, item.PurchaseOrderNumber, background);
                BodyCell(table, FormatDirection(item.DirectionType.ToString()), background);
                BodyCell(table, GetText(item, "DirectionOptionName", "DirectionOption", "TypeName", "TransactionType"), background);
                BodyCell(table, GetText(item, "SupplierName", "Supplier"), background);
                BodyCell(table, GetText(item, "MaterialName", "Material"), background);

                BodyCell(table, FormatWeight(item.FirstWeight), background, alignRight: true);
                BodyCell(table, item.SecondWeight.HasValue ? FormatWeight(item.SecondWeight.Value) : "-", background, alignRight: true);
                BodyCell(table, item.BagCount?.ToString("N0") ?? "-", background, alignRight: true);
                BodyCell(table, item.BagUnitWeightGrams.HasValue ? item.BagUnitWeightGrams.Value.ToString("N3") : "-", background, alignRight: true);
                BodyCell(table, item.BagDeductionDisplay.ToString("N3"), background, alignRight: true);
                BodyCell(table, FormatWeight(item.ScaleNetWeightDisplay), background, alignRight: true);
                BodyCell(table, item.QualityDeductionKg.ToString("N3"), background, alignRight: true);
                BodyCell(table, item.FinalNetWeightDisplay.ToString("N3"), background, alignRight: true);

                BodyCell(table, item.Status.ToString(), background);

                index++;
            }
        });
    }

    private void HeaderCell(IContainer container, string text, bool alignRight = false)
    {
        var cell = container
            .Border(0.5f)
            .BorderColor(Colors.Grey.Darken1)
            .Background(Colors.Green.Darken3)
            .PaddingVertical(5)
            .PaddingHorizontal(ReportPdfLayout.CellHorizontalPadding);

        if (alignRight)
            cell = cell.AlignRight();

        cell.Text(text)
            .Bold()
            .FontSize(ReportPdfLayout.FontSize)
            .FontColor(Colors.White);
    }

    private void BodyCell(TableDescriptor table, string? text, string background, bool alignRight = false)
    {
        var cell = table.Cell()
            .BorderBottom(0.5f)
            .BorderColor(Colors.Grey.Lighten2)
            .Background(background)
            .PaddingVertical(5)
            .PaddingHorizontal(ReportPdfLayout.CellHorizontalPadding);

        if (alignRight)
            cell = cell.AlignRight();

        cell.Text(string.IsNullOrWhiteSpace(text) ? "-" : text)
            .FontSize(ReportPdfLayout.FontSize)
            .FontColor(Colors.Grey.Darken4);
    }

    private static void SnapshotCell(TableDescriptor table, string? snapshotPath, string background)
    {
        var cell = table.Cell()
            .BorderBottom(0.5f)
            .BorderColor(Colors.Grey.Lighten2)
            .Background(background)
            .PaddingVertical(2)
            .PaddingHorizontal(3)
            .AlignCenter()
            .AlignMiddle();

        if (!string.IsNullOrWhiteSpace(snapshotPath) && File.Exists(snapshotPath))
        {
            cell.Element(box => box
                .Width(26)
                .Height(26)
                .Border(0.5f)
                .BorderColor(Colors.Grey.Lighten1)
                .Image(snapshotPath)
                .FitArea());
        }
        else
        {
            cell.Text("-")
                .FontSize(ReportPdfLayout.FontSize)
                .FontColor(Colors.Grey.Darken4);
        }
    }

    private static string? GetReportSnapshotPath(TruckMate.Application.DTOs.Transactions.WeighTransactionDto item)
    {
        if (item.Snapshots is null || item.Snapshots.Count == 0)
            return null;

        return item.Snapshots
            .OrderBy(s => s.WeighStage)
            .ThenBy(s => s.Id)
            .SelectMany(s => new[] { s.Cam1ImagePath, s.Cam2ImagePath, s.Cam3ImagePath, s.Cam4ImagePath })
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    private void ComposeReportFooter(IContainer container)
    {
        container
            .PaddingTop(5)
            .BorderTop(0.5f)
            .BorderColor(Colors.Grey.Lighten2)
            .Row(row =>
            {
                row.RelativeItem()
                    .AlignLeft()
                    .Text("Generated by TruckMate Weighbridge Management System")
                    .FontSize(7)
                    .FontColor(Colors.Grey.Darken1);

                row.RelativeItem()
                    .AlignRight()
                    .Text(text =>
                    {
                        text.Span("Page ").FontSize(7);
                        text.CurrentPageNumber().FontSize(7);
                        text.Span(" of ").FontSize(7);
                        text.TotalPages().FontSize(7);
                    });
            });
    }

    private static string FormatWeight(decimal value)
    {
        return value.ToString("N0");
    }

    private static string FormatDirection(string direction)
    {
        return direction.Equals("GR", StringComparison.OrdinalIgnoreCase)
            ? "IN"
            : direction.Equals("GD", StringComparison.OrdinalIgnoreCase)
                ? "OUT"
                : direction.Equals("IT", StringComparison.OrdinalIgnoreCase)
                    ? "INTERNAL TRANSFER"
                    : direction;
    }

    private static string LookupDisplayName(string? name, int id)
    {
        return string.IsNullOrWhiteSpace(name) ? id.ToString() : name.Trim();
    }

    private static string OptionalDisplayName(string? name)
    {
        return string.IsNullOrWhiteSpace(name) ? "-" : name.Trim();
    }

    private static string FormatDate(DateTime? value)
    {
        return PdfDateTimeFormatter.FormatDate(value);
    }

    private static string GetText(object source, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var property = source.GetType().GetProperty(propertyName);

            if (property is null)
                continue;

            var value = property.GetValue(source);

            if (value is null)
                continue;

            var text = value.ToString();

            if (!string.IsNullOrWhiteSpace(text))
                return text;
        }

        return "-";
    }

    private static DateTime? GetDateTime(object source, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var property = source.GetType().GetProperty(propertyName);

            if (property is null)
                continue;

            var value = property.GetValue(source);

            if (value is DateTime dateTime)
                return dateTime;
        }

        return null;
    }

    private static string? GetExistingLogoPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        return File.Exists(path) ? path : null;
    }

    private static float Cm(float value)
    {
        return value * 28.3464567f;
    }
}
