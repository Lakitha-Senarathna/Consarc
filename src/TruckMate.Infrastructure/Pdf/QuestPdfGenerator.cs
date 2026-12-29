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
                    page.Size(Cm(21.6f), hasImages ? Cm(17.5f) : Cm(14.0f));
                    page.MarginVertical(14);
                    page.MarginHorizontal(22);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));

                    page.Background().Element(ComposeOriginalCopyWatermark);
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
                    page.Size(Cm(21.6f), hasImages ? Cm(17.5f) : Cm(14.0f));
                    page.MarginVertical(14);
                    page.MarginHorizontal(22);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));

                    page.Background().Element(ComposeOriginalCopyWatermark);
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
            column.Spacing(6);

            column.Item().Element(c => ComposeTicketHeader(c, model.CompanyProfile));

            column.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem(1.15f).Element(c => ComposeTicketLeftDetails(c, tx));
                row.ConstantItem(18);
                row.RelativeItem(0.95f).Element(c => ComposeTicketRightDetails(c, tx, includeDateOut: false));
            });

            column.Item().PaddingTop(10).Element(c => ComposeTicketWeights(
                c,
                tx.FirstWeight,
                secondWeight: null,
                netWeight: null));

            column.Item().PaddingTop(8).Element(c => ComposeTicketRemarks(
                c,
                BuildStageRemarks(tx, isInitial: true),
                secondRemark: null,
                includeSecondRemark: false));

            if (hasImages)
                column.Item().PaddingTop(4).Element(c => ComposeCompactTicketImages(c, model.SnapshotPaths));

            column.Item().ExtendVertical();
            column.Item().Element(c => ComposeTicketSignatures(c, tx.OperatorName));
            column.Item().PaddingTop(2).Element(ComposeTicketFooter);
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
        var secondWeight = tx.SecondWeight ?? 0m;
        var netWeight = tx.NetWeight ?? Math.Abs(tx.FirstWeight - secondWeight);

        container.Column(column =>
        {
            column.Spacing(6);

            column.Item().Element(c => ComposeTicketHeader(c, model.CompanyProfile));

            column.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem(1.15f).Element(c => ComposeTicketLeftDetails(c, tx));
                row.ConstantItem(18);
                row.RelativeItem(0.95f).Element(c => ComposeTicketRightDetails(c, tx, includeDateOut: true));
            });

            column.Item().PaddingTop(10).Element(c => ComposeTicketWeights(
                c,
                tx.FirstWeight,
                secondWeight: secondWeight,
                netWeight: netWeight));

            column.Item().PaddingTop(8).Element(c => ComposeTicketRemarks(
                c,
                BuildStageRemarks(tx, isInitial: true),
                secondRemark: BuildStageRemarks(tx, isInitial: false),
                includeSecondRemark: true));

            if (hasImages)
                column.Item().PaddingTop(4).Element(c => ComposeCompactTicketImages(c, model.SnapshotPaths));

            column.Item().ExtendVertical();
            column.Item().Element(c => ComposeTicketSignatures(c, tx.OperatorName));
            column.Item().PaddingTop(2).Element(ComposeTicketFooter);
        });
    }

    // =========================================================
    // SHARED TICKET HELPERS
    // =========================================================

    private static void ComposeOriginalCopyWatermark(IContainer container)
    {
        container
            .AlignCenter()
            .AlignMiddle()
            .Rotate(-22)
            .Text("ORIGINAL COPY")
            .FontSize(34)
            .Bold()
            .FontColor("#E5E7EB");
    }

    private static void ComposeTicketHeader(
        IContainer container,
        TruckMate.Application.DTOs.Settings.CompanyProfileDto company)
    {
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().AlignBottom().Column(left =>
                {
                    left.Item().Text(company.Name ?? string.Empty).Bold().FontSize(17);

                    if (!string.IsNullOrWhiteSpace(company.Address))
                        left.Item().PaddingTop(1).Text(company.Address.Trim()).FontSize(8.5f);

                    if (!string.IsNullOrWhiteSpace(company.Contact))
                        left.Item().Text(company.Contact.Trim()).FontSize(8f);
                });

                row.ConstantItem(175).AlignBottom().Column(right =>
                {
                    right.Item().AlignCenter().Text("WEIGHBRIDGE TICKET").Bold().FontSize(12.5f);
                    right.Item().AlignCenter().Text("ORIGINAL COPY").SemiBold().FontSize(8.5f);
                });
            });

            column.Item().PaddingTop(6).LineHorizontal(1);
        });
    }

    private static void ComposeTicketLeftDetails(
        IContainer container,
        TruckMate.Application.DTOs.Transactions.WeighTransactionDto tx)
    {
        container.Column(column =>
        {
            column.Spacing(3.5f);

            TicketKeyValueRow(column, "TRANSACTION NO", tx.TransactionNumber);
            TicketKeyValueRow(column, "VEHICLE NO", tx.VehicleNumber);
            TicketKeyValueRow(column, "MODE", BuildModeText(tx));
            TicketKeyValueRow(column, "SUPPLIER", LookupDisplayName(tx.SupplierName, tx.SupplierId));
            TicketKeyValueRow(column, "MATERIAL", LookupDisplayName(tx.MaterialName, tx.MaterialId));
        });
    }

    private static void ComposeTicketRightDetails(
        IContainer container,
        TruckMate.Application.DTOs.Transactions.WeighTransactionDto tx,
        bool includeDateOut)
    {
        container.Column(column =>
        {
            column.Spacing(3.5f);

            TicketKeyValueRow(column, "TRANSPORTER", OptionalDisplayName(tx.TransporterName), labelWidth: 92);
            TicketKeyValueRow(column, "DRIVER", OptionalDisplayName(tx.DriverName), labelWidth: 92);
            TicketKeyValueRow(
                column,
                "DATE/TIME IN",
                PdfDateTimeFormatter.FormatTicketDateTime(tx.FirstWeightDateTimeUtc),
                labelWidth: 92);

            if (includeDateOut)
            {
                TicketKeyValueRow(
                    column,
                    "DATE/TIME OUT",
                    PdfDateTimeFormatter.FormatTicketDateTime(tx.SecondWeightDateTimeUtc),
                    labelWidth: 92);
            }
        });
    }

    private static void ComposeTicketWeights(
        IContainer container,
        decimal firstWeight,
        decimal? secondWeight,
        decimal? netWeight)
    {
        container.Column(column =>
        {
            column.Spacing(5);

            TicketWeightRow(column, "1ST WEIGHT", firstWeight);

            if (secondWeight.HasValue)
                TicketWeightRow(column, "2ND WEIGHT", secondWeight.Value);

            if (netWeight.HasValue)
                TicketWeightRow(column, "NET WEIGHT", netWeight.Value);
        });
    }

    private static void ComposeTicketRemarks(
        IContainer container,
        string firstRemark,
        string? secondRemark,
        bool includeSecondRemark)
    {
        container.Column(column =>
        {
            column.Spacing(4);

            TicketKeyValueRow(column, "1ST REMARK", firstRemark);

            if (includeSecondRemark)
                TicketKeyValueRow(column, "2ND REMARK", secondRemark ?? string.Empty);
        });
    }

    private static void TicketKeyValueRow(
        ColumnDescriptor column,
        string label,
        string value,
        float labelWidth = 96,
        float fontSize = 9.5f)
    {
        column.Item().Row(row =>
        {
            row.ConstantItem(labelWidth).Text(label).FontSize(fontSize);
            row.ConstantItem(12).Text(":").FontSize(fontSize);
            row.RelativeItem().Text(value ?? string.Empty).FontSize(fontSize);
        });
    }

    private static void TicketWeightRow(ColumnDescriptor column, string label, decimal weightKg)
    {
        column.Item().Row(row =>
        {
            row.ConstantItem(96).Text(label).FontSize(13.5f);
            row.ConstantItem(12).Text(":").FontSize(13.5f);
            row.RelativeItem().Text($"{FormatWeight(weightKg)} kg").FontSize(13.5f);
        });
    }

    private static string BuildModeText(TruckMate.Application.DTOs.Transactions.WeighTransactionDto tx)
    {
        var direction = FormatDirection(tx.DirectionType.ToString());
        var option = tx.DirectionOptionName?.Trim();

        if (string.IsNullOrWhiteSpace(option)
            || string.Equals(direction, option, StringComparison.OrdinalIgnoreCase))
        {
            return direction;
        }

        return $"{direction} - {option}";
    }

    private static string BuildStageRemarks(
        TruckMate.Application.DTOs.Transactions.WeighTransactionDto tx,
        bool isInitial)
    {
        if (tx.Remarks is null || tx.Remarks.Count == 0)
            return string.Empty;

        return string.Join(" | ",
            tx.Remarks
                .Where(x => x.IsInitial == isInitial)
                .Select(x => x.Text)
                .Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    private void ComposeCompactTicketImages(IContainer container, IReadOnlyCollection<string> snapshotPaths)
    {
        var validImages = snapshotPaths
            .Where(x => !string.IsNullOrWhiteSpace(x) && File.Exists(x))
            .Take(4)
            .ToList();

        if (validImages.Count == 0)
            return;

        container.Border(0.75f).Padding(4).Column(column =>
        {
            column.Item().Text("CAMERA IMAGES").SemiBold().FontSize(7.5f);

            column.Item().PaddingTop(2).Table(table =>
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
                        .Height(Cm(2.5f))
                        .Border(0.75f)
                        .Element(c => c.Image(imagePath).FitArea());
                }
            });
        });
    }

    private static void ComposeTicketSignatures(IContainer container, string? operatorName)
    {
        var displayOperator = string.IsNullOrWhiteSpace(operatorName) ? " " : operatorName.Trim();

        container.Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text(displayOperator).SemiBold().FontSize(8.5f);
                col.Item().PaddingTop(1).Text("---------------------------").FontSize(8.5f);
                col.Item().Text("OPERATOR SIGNATURE").SemiBold().FontSize(8f);
            });

            row.ConstantItem(20);

            row.RelativeItem().AlignBottom().Column(col =>
            {
                col.Item().AlignCenter().Text("---------------------------").FontSize(8.5f);
                col.Item().AlignCenter().Text("DRIVER SIGNATURE").SemiBold().FontSize(8f);
            });

            row.ConstantItem(20);

            row.RelativeItem().AlignBottom().Column(col =>
            {
                col.Item().AlignCenter().Text("---------------------------").FontSize(8.5f);
                col.Item().AlignCenter().Text("CHECKED BY SUPERVISOR").SemiBold().FontSize(8f);
            });
        });
    }

    private static void ComposeTicketFooter(IContainer container)
    {
        container.Column(column =>
        {
            column.Item().LineHorizontal(1);
            column.Item().PaddingTop(3).Row(row =>
            {
                row.RelativeItem().AlignLeft()
                    .Text("DESIGN BY: RESEARCH & DEVELOPMENT TEAM AT HAYLEYS AVENTURA (PVT) LTD")
                    .FontSize(7f);

                row.ConstantItem(140).AlignRight()
                    .Text("CONTACT : 011-799 9777")
                    .FontSize(7f);
            });
        });
    }

    private static bool HasImages(IReadOnlyCollection<string> snapshotPaths)
    {
        return snapshotPaths.Any(x => !string.IsNullOrWhiteSpace(x) && File.Exists(x));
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
