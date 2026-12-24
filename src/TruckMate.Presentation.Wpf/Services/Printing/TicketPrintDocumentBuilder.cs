using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using TruckMate.Application.Printing;
using TruckMate.Domain.Enums;

namespace TruckMate.Presentation.Wpf.Services.Printing;

internal static class TicketPrintDocumentBuilder
{
    private const double Dpi = 96.0;
    private const double CmToPx = Dpi / 2.54;

    private const double TicketWidthCm = 21.6;
    private const double TicketHeightCm = 14.0;

    // DIMO printer calibration offsets.
    // Positive TopOffset moves full ticket content DOWN.
    // Positive LeftOffset moves full ticket content RIGHT.
    // If header is still cut, increase this slowly: 1.25 -> 1.45 -> 1.65.
    // If footer gets cut, reduce this value.
    //private const double PrintOffsetTopCm = 1.65;
    //private const double PrintOffsetLeftCm = 0.00;
    private const double PrintOffsetTopCm = 0.00;
    private const double PrintOffsetLeftCm = 0.00;

    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        options.WidthCm = TicketWidthCm;
        options.HeightCm = TicketHeightCm;

        var page = new FixedPage
        {
            Width = TicketWidthCm * CmToPx,
            Height = TicketHeightCm * CmToPx,
            Background = Brushes.White
        };

        switch (request.Layout)
        {
            case TicketPrintLayout.SplitFirstPass:
                ComposeSplitFirstPass(page, request);
                break;

            case TicketPrintLayout.SplitSecondPass:
                ComposeSplitSecondPass(page, request);
                break;

            case TicketPrintLayout.FullFinal:
                ComposeFullFinal(page, request);
                break;

            default:
                throw new InvalidOperationException("Unsupported ticket print layout.");
        }

        var pageContent = new PageContent();
        ((IAddChild)pageContent).AddChild(page);

        var document = new FixedDocument();
        document.Pages.Add(pageContent);

        return document;
    }

    // =========================================================
    // SPLIT MODE
    // =========================================================

    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
    {
        AddOriginalOrDuplicateWatermark(page, d);
        AddCommonHeader(page, d);

        AddFirstWeightDetails(page, d);
        AddSecondWeightLabelsOnly(page);

        AddSignatures(page, d);
        AddFooter(page);
    }

    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
    {
        // Second pass prints ONLY the remaining data on same exact positions.
        AddSecondWeightValuesOnly(page, d);
    }

    // =========================================================
    // FULL FINAL / REPRINT
    // =========================================================

    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
    {
        AddOriginalOrDuplicateWatermark(page, d);
        AddCommonHeader(page, d);

        AddFirstWeightDetails(page, d);
        AddSecondWeightFull(page, d);

        AddSignatures(page, d);
        AddFooter(page);
    }

    // =========================================================
    // HEADER
    // =========================================================

    private static void AddCommonHeader(FixedPage page, TicketPrintRequest d)
    {
        AddText(page, d.CompanyName, 0.35, 1.30, 21, true);

        if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
            AddText(page, d.CompanyAddress, 1.05, 1.30, 12.5, true);

        if (!string.IsNullOrWhiteSpace(d.CompanyContact))
            AddText(page, d.CompanyContact, 1.52, 1.30, 10.5, true);

        AddHorizontalRule(page, 2.05, 1.00, 19.60, 1.0);

        AddText(page, "WEIGHBRIDGE TICKET", 0.60, 16.50, 15, true);

        var copyText = IsDuplicateCopy(d)
            ? "DUPLICATE COPY"
            : "ORIGINAL COPY";

        AddText(page, copyText, 1.12, 17.10, 9.5, true);
    }

    // =========================================================
    // FIRST WEIGHT DETAILS
    // =========================================================

    private static void AddFirstWeightDetails(FixedPage page, TicketPrintRequest d)
    {
        // PO NO removed for DIMO.

        // Value columns are bounded by TicketColumnLayout (left values stop before the right-column labels,
        // right values stop at the page margin). Long values step the font down, wrap (where the slot is tall
        // enough) or are trimmed with an ellipsis - see AddColumnValue.
        const int wrapLines = 2;

        AddText(page, "TRANSACTION NO", 2.95, 1.30);
        AddText(page, ":", 2.95, 5.00);
        AddColumnValue(page, d.TransactionNumber, 2.95, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left);

        // Vehicle No moved up.
        AddText(page, "VEHICLE NO", 3.45, 1.30);
        AddText(page, ":", 3.45, 5.00);
        AddColumnValue(page, d.VehicleNumber, 3.45, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left);

        AddText(page, "MODE", 3.95, 1.30);
        AddText(page, ":", 3.95, 5.00);
        AddColumnValue(page, BuildDirectionText(d), 3.95, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left);

        AddText(page, "SUPPLIER", 4.45, 1.30);
        AddText(page, ":", 4.45, 5.00);
        AddColumnValue(
            page, d.Supplier, 4.45, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            maxLines: wrapLines, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        AddText(page, "MATERIAL", 4.95, 1.30);
        AddText(page, ":", 4.95, 5.00);
        AddColumnValue(
            page, d.Material, 4.95, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            maxLines: wrapLines, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        AddText(page, "PO NUMBER", 5.45, 1.30);
        AddText(page, ":", 5.45, 5.00);
        AddColumnValue(
            page, d.PurchaseOrderNumber, 5.45, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            maxLines: wrapLines, maxHeightCm: TicketColumnLayout.PurchaseOrderSlotHeightCm);

        AddText(page, "TRANSPORTER", 2.95, 11.80);
        AddText(page, ":", 2.95, 16.00);
        AddColumnValue(
            page, d.Transporter, 2.95, TicketColumnLayout.RightValueLeftCm, TicketColumn.Right,
            maxLines: wrapLines, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        AddText(page, "DRIVER", 3.45, 11.80);
        AddText(page, ":", 3.45, 16.00);
        AddColumnValue(
            page, d.Driver, 3.45, TicketColumnLayout.RightValueLeftCm, TicketColumn.Right,
            maxLines: wrapLines, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        AddText(page, "DATE/TIME IN", 3.95, 11.80);
        AddText(page, ":", 3.95, 16.00);
        AddColumnValue(page, d.DateTimeInText, 3.95, TicketColumnLayout.RightValueLeftCm, TicketColumn.Right, 12, true);

        AddText(page, "BAG COUNT", 4.95, 11.80);
        AddText(page, ":", 4.95, 16.00);
        AddColumnValue(page, d.BagCountText, 4.95, TicketColumnLayout.RightValueLeftCm, TicketColumn.Right);

        // Bag summary ("NAME xCOUNT, NAME xCOUNT") stays on ONE line: font steps down to 8, then ellipsis.
        // The right column is empty at this height, so the lower block keeps its 13.90 cm width.
        if (!string.IsNullOrWhiteSpace(d.BagSummaryText))
        {
            AddFittedText(
                page, d.BagSummaryText, 8.40, TicketColumnLayout.LeftValueLeftCm,
                TicketColumnLayout.LowerBlockWidthCm, 10, false, 1, double.PositiveInfinity,
                TicketColumnLayout.DefaultMinFontSize);
        }

        AddText(page, "1st WEIGHT", 6.35, 1.30, 16, true);
        AddText(page, ":", 6.35, 5.00, 16, true);
        AddColumnValue(
            page, FormatWeight(d.FirstWeightText), 6.35, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            TicketColumnLayout.LargestOtherValueFontSize, true);

        AddText(page, "1st REMARK", 9.05, 1.30, 12, true);
        AddText(page, ":", 9.05, 5.00, 12, true);
        AddWrappedText(page, FirstRemark(d), 9.05, 5.50, 13.90, 12, true, 0.60);
    }

    // =========================================================
    // SECOND WEIGHT DETAILS
    // =========================================================

    private static void AddSecondWeightLabelsOnly(FixedPage page)
    {
        AddText(page, "DATE/TIME OUT", 4.45, 11.80);
        AddText(page, ":", 4.45, 16.00);

        AddText(page, "2nd WEIGHT", 7.05, 1.30, 16, true);
        AddText(page, ":", 7.05, 5.00, 16, true);

        AddText(page, "SCALE NET", 7.75, 1.30, 16, true);
        AddText(page, ":", 7.75, 5.00, 16, true);

        AddText(page, "2nd REMARK", 9.75, 1.30, 12, true);
        AddText(page, ":", 9.75, 5.00, 12, true);
    }

    private static void AddSecondWeightValuesOnly(FixedPage page, TicketPrintRequest d)
    {
        AddColumnValue(page, d.DateTimeOutText, 4.45, TicketColumnLayout.RightValueLeftCm, TicketColumn.Right, 12, true);

        AddColumnValue(
            page, FormatWeight(d.SecondWeightText), 7.05, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            TicketColumnLayout.LargestOtherValueFontSize, true);

        AddColumnValue(
            page, FormatWeight(ScaleNetWeightText(d)), 7.75, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            TicketColumnLayout.LargestOtherValueFontSize, true);
        AddFinalWeightInformation(page, d);

        AddWrappedText(page, SecondRemark(d), 9.75, 5.50, 13.90, 12, true, 0.60);
    }

    private static void AddSecondWeightFull(FixedPage page, TicketPrintRequest d)
    {
        AddText(page, "DATE/TIME OUT", 4.45, 11.80);
        AddText(page, ":", 4.45, 16.00);
        AddColumnValue(page, d.DateTimeOutText, 4.45, TicketColumnLayout.RightValueLeftCm, TicketColumn.Right, 12, true);

        AddText(page, "2nd WEIGHT", 7.05, 1.30, 16, true);
        AddText(page, ":", 7.05, 5.00, 16, true);
        AddColumnValue(
            page, FormatWeight(d.SecondWeightText), 7.05, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            TicketColumnLayout.LargestOtherValueFontSize, true);

        AddText(page, "SCALE NET", 7.75, 1.30, 16, true);
        AddText(page, ":", 7.75, 5.00, 16, true);
        AddColumnValue(
            page, FormatWeight(ScaleNetWeightText(d)), 7.75, TicketColumnLayout.LeftValueLeftCm, TicketColumn.Left,
            TicketColumnLayout.LargestOtherValueFontSize, true);

        AddFinalWeightInformation(page, d);

        AddText(page, "2nd REMARK", 9.75, 1.30, 12, true);
        AddText(page, ":", 9.75, 5.00, 12, true);
        AddWrappedText(page, SecondRemark(d), 9.75, 5.50, 13.90, 12, true, 0.60);
    }

    private static void AddFinalWeightInformation(FixedPage page, TicketPrintRequest d)
    {
        if (string.IsNullOrWhiteSpace(d.BagDeductionText) &&
            string.IsNullOrWhiteSpace(d.FinalNetWeightText))
        {
            return;
        }

        AddText(page, "BAG DEDUCTION", 5.45, 11.80, 13, true);
        AddText(page, ":", 5.45, 16.00, 13, true);
        AddColumnValue(
            page, FormatDecimalWeight(d.BagDeductionText), 5.45, TicketColumnLayout.RightValueLeftCm,
            TicketColumn.Right, 14, true);

        if (!string.IsNullOrWhiteSpace(d.QualityDeductionText))
        {
            AddText(page, "QUALITY DEDUCT", 6.45, 11.80, 11, true);
            AddText(page, ":", 6.45, 16.00, 11, true);
            AddColumnValue(
                page, FormatDecimalWeight(d.QualityDeductionText), 6.45, TicketColumnLayout.RightValueLeftCm,
                TicketColumn.Right, 12, true);
        }

        if (!string.IsNullOrWhiteSpace(d.NetAfterBagsText))
        {
            AddText(page, "AFTER BAGS", 6.95, 11.80, 11, true);
            AddText(page, ":", 6.95, 16.00, 11, true);
            AddColumnValue(
                page, FormatDecimalWeight(d.NetAfterBagsText), 6.95, TicketColumnLayout.RightValueLeftCm,
                TicketColumn.Right, 12, true);
        }

        AddText(page, "FINAL NET WEIGHT", 5.95, 11.80, 13, true);
        AddText(page, ":", 5.95, 16.00, 13, true);

        // Final Net stays the most prominent value: 20, stepping down at most to the largest other value font (16)
        // so a 6-digit 3-decimal figure still fits on one line before the page margin.
        AddColumnValue(
            page, FormatDecimalWeight(FinalNetWeightText(d)), 5.90, TicketColumnLayout.RightValueLeftCm,
            TicketColumn.Right, TicketColumnLayout.FinalNetFontSize, true, 1, double.PositiveInfinity,
            TicketColumnLayout.FinalNetMinFontSize);
    }

    // =========================================================
    // SIGNATURES / FOOTER
    // =========================================================

    private static void AddSignatures(FixedPage page, TicketPrintRequest d)
    {
        const double operatorNameTop = 10.72;
        const double lineTop = 10.98;
        const double textTop = 11.34;

        var operatorName = string.IsNullOrWhiteSpace(d.OperatorName)
            ? string.Empty
            : d.OperatorName.Trim();

        if (!string.IsNullOrWhiteSpace(operatorName))
            AddText(page, operatorName, operatorNameTop, 1.12, 9.5, true);

        AddText(page, "----------------------", lineTop, 1.00, 10.5, true);
        AddText(page, "Operator Signature", textTop, 1.05, 9.2, true);

        AddText(page, "----------------------", lineTop, 7.30, 10.5, true);
        AddText(page, "Driver Signature", textTop, 7.45, 9.2, true);

        AddText(page, "----------------------", lineTop, 13.55, 10.5, true);
        AddText(page, "Checked by Supervisor", textTop, 13.30, 9.2, true);
    }

    private static void AddFooter(FixedPage page)
    {
        AddHorizontalRule(page, 12.05, 1.00, 19.60, 0.8);

        AddText(
            page,
            "DESIGN BY: Research & Development Team at Hayleys Aventura (PVT) Ltd",
            12.22,
            1.30,
            7.2,
            true);

        AddText(
            page,
            "CONTACT : 011-799 9777",
            12.22,
            16.60,
            7.2,
            true);
    }

    // =========================================================
    // WATERMARK
    // =========================================================

    private static void AddOriginalOrDuplicateWatermark(FixedPage page, TicketPrintRequest d)
    {
        var text = IsDuplicateCopy(d)
            ? "DUPLICATE COPY"
            : "ORIGINAL COPY";

        var tb = new TextBlock
        {
            Text = text,
            Width = 19.5 * CmToPx,
            Height = 2.0 * CmToPx,
            TextAlignment = TextAlignment.Center,
            FontSize = 34,
            FontWeight = FontWeights.Bold,
            FontFamily = new FontFamily("Segoe UI"),
            Foreground = new SolidColorBrush(Color.FromArgb(32, 0, 0, 0)),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(-18)
        };

        FixedPage.SetTop(tb, ToPxTop(5.10));
        FixedPage.SetLeft(tb, ToPxLeft(1.00));
        page.Children.Add(tb);
    }

    // =========================================================
    // LOW LEVEL DRAWING HELPERS
    // =========================================================

    private static void AddText(
        FixedPage page,
        string? text,
        double topCm,
        double leftCm,
        double fs = 14,
        bool bold = true)
    {
        var effectiveLeftCm = leftCm + PrintOffsetLeftCm;

        var tb = new TextBlock
        {
            Text = ToPrintUpper(text),
            FontSize = fs,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontFamily = new FontFamily("Segoe UI"),
            Foreground = Brushes.Black,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = Math.Max(0.5, TicketWidthCm - effectiveLeftCm - 0.40) * CmToPx
        };

        FixedPage.SetTop(tb, ToPxTop(topCm));
        FixedPage.SetLeft(tb, ToPxLeft(leftCm));
        page.Children.Add(tb);
    }

    // Value placed in the left or right column, bounded by TicketColumnLayout so it cannot reach the
    // neighbouring column (left values end 0.30 cm before the right-column labels; right values end at the
    // page margin). Fitting rules (font step-down, wrap, ellipsis) live in TicketColumnLayout.Fit.
    private static void AddColumnValue(
        FixedPage page,
        string? text,
        double topCm,
        double leftCm,
        TicketColumn column,
        double fs = 14,
        bool bold = true,
        int maxLines = 1,
        double maxHeightCm = double.PositiveInfinity,
        double minFs = TicketColumnLayout.DefaultMinFontSize)
    {
        var widthCm = TicketColumnLayout.MaxValueWidthCm(column, leftCm);

        // The global left calibration offset shifts the right edge of right-column values too.
        if (column == TicketColumn.Right)
            widthCm = Math.Max(0.5, widthCm - PrintOffsetLeftCm);

        AddFittedText(page, text, topCm, leftCm, widthCm, fs, bold, maxLines, maxHeightCm, minFs);
    }

    private static void AddFittedText(
        FixedPage page,
        string? text,
        double topCm,
        double leftCm,
        double widthCm,
        double fs,
        bool bold,
        int maxLines,
        double maxHeightCm,
        double minFs)
    {
        var fit = TicketColumnLayout.Fit(ToPrintUpper(text), fs, widthCm, maxLines, maxHeightCm, minFs);

        var tb = new TextBlock
        {
            Text = fit.DisplayText,
            FontSize = fit.FontSize,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontFamily = new FontFamily("Segoe UI"),
            Foreground = Brushes.Black,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = widthCm * CmToPx
        };

        if (fit.Lines > 1)
        {
            // Bounded block: the helper picked a font/line height whose block fits the row slot.
            tb.TextWrapping = TextWrapping.Wrap;
            tb.LineHeight = fit.FontSize * TicketColumnLayout.LineHeightFactor;
            tb.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            tb.MaxHeight = (fit.BlockHeightCm * CmToPx) + 1.0;
        }

        FixedPage.SetTop(tb, ToPxTop(topCm));
        FixedPage.SetLeft(tb, ToPxLeft(leftCm));
        page.Children.Add(tb);
    }

    private static void AddWrappedText(
        FixedPage page,
        string? text,
        double topCm,
        double leftCm,
        double widthCm,
        double fs = 10,
        bool bold = true,
        double maxHeightCm = 0.75)
    {
        var tb = new TextBlock
        {
            Text = ToPrintUpper(text),
            Width = widthCm * CmToPx,
            MaxHeight = maxHeightCm * CmToPx,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = fs,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontFamily = new FontFamily("Segoe UI"),
            Foreground = Brushes.Black
        };

        FixedPage.SetTop(tb, ToPxTop(topCm));
        FixedPage.SetLeft(tb, ToPxLeft(leftCm));
        page.Children.Add(tb);
    }

    private static void AddHorizontalRule(
        FixedPage page,
        double topCm,
        double leftCm,
        double widthCm,
        double thicknessPx = 0.8)
    {
        var line = new Rectangle
        {
            Width = widthCm * CmToPx,
            Height = thicknessPx,
            Fill = Brushes.Black,
            SnapsToDevicePixels = true
        };

        FixedPage.SetTop(line, ToPxTop(topCm));
        FixedPage.SetLeft(line, ToPxLeft(leftCm));
        page.Children.Add(line);
    }

    private static double ToPxTop(double topCm)
    {
        return (topCm + PrintOffsetTopCm) * CmToPx;
    }

    private static double ToPxLeft(double leftCm)
    {
        return (leftCm + PrintOffsetLeftCm) * CmToPx;
    }

    // =========================================================
    // VALUE HELPERS
    // =========================================================

    private static bool IsDuplicateCopy(TicketPrintRequest d)
    {
        return !string.IsNullOrWhiteSpace(d.CopyTag) &&
               d.CopyTag.Trim().Equals("Duplicate Copy", StringComparison.OrdinalIgnoreCase);
    }

    private static string ToPrintUpper(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.Trim().ToUpper(CultureInfo.CurrentCulture);

        // Keep weight unit in standard lowercase format: kg
        text = text.Replace(" KG", " kg", StringComparison.OrdinalIgnoreCase);

        return text;
    }

    private static string BuildDirectionText(TicketPrintRequest d)
    {
        var direction = d.DirectionText?.Trim();

        direction = direction switch
        {
            "GR" => "IN",
            "GD" => "OUT",
            "IT" => "INTERNAL TRANSFER",
            _ => direction
        };

        if (string.IsNullOrWhiteSpace(d.DirectionSubType) ||
            string.Equals(direction, d.DirectionSubType.Trim(), StringComparison.OrdinalIgnoreCase))
            return direction ?? string.Empty;

        return $"{direction} - {d.DirectionSubType.Trim()}";
    }

    private static string FirstRemark(TicketPrintRequest d)
    {
        return !string.IsNullOrWhiteSpace(d.FirstWeightRemark)
            ? d.FirstWeightRemark
            : d.Remark ?? string.Empty;
    }

    private static string SecondRemark(TicketPrintRequest d)
    {
        return !string.IsNullOrWhiteSpace(d.SecondWeightRemark)
            ? d.SecondWeightRemark
            : string.Empty;
    }

    private static string FormatWeight(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.Trim();

        if (text.Equals("-", StringComparison.OrdinalIgnoreCase))
            return "-";

        text = text.Replace("kg", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

        if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ||
            decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out parsed))
        {
            return $"{parsed:N0} kg";
        }

        return $"{text} kg";
    }

    private static string ScaleNetWeightText(TicketPrintRequest request)
    {
        return string.IsNullOrWhiteSpace(request.ScaleNetWeightText)
            ? request.NetWeightText
            : request.ScaleNetWeightText;
    }

    private static string FinalNetWeightText(TicketPrintRequest request)
    {
        return string.IsNullOrWhiteSpace(request.FinalNetWeightText)
            ? ScaleNetWeightText(request)
            : request.FinalNetWeightText;
    }

    private static string FormatDecimalWeight(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.Trim().Replace("kg", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

        if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ||
            decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out parsed))
        {
            return $"{parsed:N3} kg";
        }

        return $"{text} kg";
    }
}



//using System.Globalization;
//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    // Your new ticket paper size
//    private const double TicketWidthCm = 21.6;
//    private const double TicketHeightCm = 14.0;

//    private const double PrintOffsetTopCm = 1.80;
//    private const double PrintOffsetLeftCm = 0.00;



//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        options.WidthCm = TicketWidthCm;
//        options.HeightCm = TicketHeightCm;

//        var page = new FixedPage
//        {
//            Width = TicketWidthCm * CmToPx,
//            Height = TicketHeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request);
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    // =========================================================
//    // SPLIT MODE
//    // =========================================================

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        // First pass prints full ticket design and all 1st weight data.
//        // 2nd weight values stay blank.
//        AddOriginalOrDuplicateWatermark(page, d);
//        AddCommonHeader(page, d);



//        AddFirstWeightDetails(page, d);
//        AddSecondWeightLabelsOnly(page);

//        AddSignatures(page, d);
//        AddFooter(page);
//    }

//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    {
//        // Second pass prints ONLY the remaining data on same exact positions.
//        // Do not print header/footer/signatures/watermark again.
//        AddSecondWeightValuesOnly(page, d);
//    }

//    // =========================================================
//    // FULL FINAL / REPRINT
//    // =========================================================

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddOriginalOrDuplicateWatermark(page, d);
//        AddCommonHeader(page, d);



//        AddFirstWeightDetails(page, d);
//        AddSecondWeightFull(page, d);

//        AddSignatures(page, d);
//        AddFooter(page);
//    }

//    // =========================================================
//    // HEADER
//    // =========================================================

//    private static void AddCommonHeader(FixedPage page, TicketPrintRequest d)
//    {
//        AddText(page, d.CompanyName, 0.55, 1.30, 21, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
//            AddText(page, d.CompanyAddress, 1.25, 1.30, 12.5, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyContact))
//            AddText(page, d.CompanyContact, 1.75, 1.30, 10.5, true);

//        AddHorizontalRule(page, 2.30, 1.00, 19.60, 1.0);

//        AddText(page, "WEIGHBRIDGE TICKET", 0.80, 16.50, 15, true);

//        var copyText = IsDuplicateCopy(d)
//            ? "DUPLICATE COPY"
//            : "ORIGINAL COPY";

//        AddText(page, copyText, 1.35, 17.10, 9.5, true);
//    }

//    // =========================================================
//    // FIRST WEIGHT DETAILS
//    // =========================================================

//    private static void AddFirstWeightDetails(FixedPage page, TicketPrintRequest d)
//    {


//        AddText(page, "TRANSACTION NO", 3.40, 1.30);
//        AddText(page, ":", 3.40, 5.00);
//        AddText(page, d.TransactionNumber, 3.40, 5.50);

//        AddText(page, "MODE", 3.90, 1.30);
//        AddText(page, ":", 3.90, 5.00);
//        AddText(page, BuildDirectionText(d), 3.90, 5.50);

//        AddText(page, "SUPPLIER", 4.40, 1.30);
//        AddText(page, ":", 4.40, 5.00);
//        AddText(page, d.Supplier, 4.40, 5.50);

//        AddText(page, "VEHICLE NO", 4.90, 1.30);
//        AddText(page, ":", 4.90, 5.00);
//        AddText(page, d.VehicleNumber, 4.90, 5.50);

//        AddText(page, "MATERIAL", 5.40, 1.30);
//        AddText(page, ":", 5.40, 5.00);
//        AddText(page, d.Material, 5.40, 5.50);

//        AddText(page, "TRANSPORTER", 3.40, 11.80);
//        AddText(page, ":", 3.40, 16.00);
//        AddText(page, d.Transporter, 3.40, 16.40);

//        AddText(page, "DRIVER", 3.90, 11.80);
//        AddText(page, ":", 3.90, 16.00);
//        AddText(page, d.Driver, 3.90, 16.40);

//        AddText(page, "DATE/TIME IN", 4.40, 11.80);
//        AddText(page, ":", 4.40, 16.00);
//        AddText(page, d.DateTimeInText, 4.40, 16.40, 12, true);

//        // moved weights up
//        AddText(page, "1st WEIGHT", 6.75, 1.30, 16, true);
//        AddText(page, ":", 6.75, 5.00, 16, true);
//        AddText(page, FormatWeight(d.FirstWeightText), 6.75, 5.50, 16, true);

//        // moved remarks up and reduced max height to prevent overlap
//        AddText(page, "1st REMARK", 9.50, 1.30, 12, true);
//        AddText(page, ":", 9.50, 5.00, 12, true);
//        AddWrappedText(page, FirstRemark(d), 9.50, 5.50, 13.90, 12, true, 0.60);
//    }

//    // =========================================================
//    // SECOND WEIGHT DETAILS
//    // =========================================================

//    private static void AddSecondWeightLabelsOnly(FixedPage page)
//    {
//        AddText(page, "DATE/TIME OUT", 4.90, 11.80);
//        AddText(page, ":", 4.90, 16.00);

//        // moved weights up
//        AddText(page, "2nd WEIGHT", 7.45, 1.30, 16, true);
//        AddText(page, ":", 7.45, 5.00, 16, true);

//        AddText(page, "NET WEIGHT", 8.15, 1.30, 18, true);
//        AddText(page, ":", 8.15, 5.00, 18, true);

//        // moved 2nd remark down enough, but not into signatures
//        AddText(page, "2nd Remark", 10.20, 1.30, 12, true);
//        AddText(page, ":", 10.20, 5.00, 12, true);
//    }

//    private static void AddSecondWeightValuesOnly(FixedPage page, TicketPrintRequest d)
//    {
//        AddText(page, d.DateTimeOutText, 4.90, 16.40, 12, true);

//        AddText(page, FormatWeight(d.SecondWeightText), 7.45, 5.50, 16, true);

//        AddText(page, FormatWeight(d.NetWeightText), 8.15, 5.50, 18, true);

//        AddWrappedText(page, SecondRemark(d), 10.20, 5.50, 13.90, 12, true, 0.60);
//    }

//    private static void AddSecondWeightFull(FixedPage page, TicketPrintRequest d)
//    {
//        AddText(page, "DATE/TIME OUT", 4.90, 11.80);
//        AddText(page, ":", 4.90, 16.00);
//        AddText(page, d.DateTimeOutText, 4.90, 16.40, 12, true);

//        AddText(page, "2nd WEIGHT", 7.45, 1.30, 16, true);
//        AddText(page, ":", 7.45, 5.00, 16, true);
//        AddText(page, FormatWeight(d.SecondWeightText), 7.45, 5.50, 16, true);

//        AddText(page, "NET WEIGHT", 8.15, 1.30, 18, true);
//        AddText(page, ":", 8.15, 5.00, 18, true);
//        AddText(page, FormatWeight(d.NetWeightText), 8.15, 5.50, 18, true);

//        AddText(page, "2nd REMARK", 10.20, 1.30, 12, true);
//        AddText(page, ":", 10.20, 5.00, 12, true);
//        AddWrappedText(page, SecondRemark(d), 10.20, 5.50, 13.90, 12, true, 0.60);
//    }

//    // =========================================================
//    // SIGNATURES / FOOTER
//    // =========================================================

//    private static void AddSignatures(FixedPage page, TicketPrintRequest d)
//    {
//        const double operatorNameTop = 11.28;
//        const double lineTop = 11.55;
//        const double textTop = 11.90;

//        var operatorName = string.IsNullOrWhiteSpace(d.OperatorName)
//            ? string.Empty
//            : d.OperatorName.Trim();

//        if (!string.IsNullOrWhiteSpace(operatorName))
//            AddText(page, operatorName, operatorNameTop, 1.10, 8.2, true);

//        AddText(page, "----------------------", lineTop, 1.00, 9.2, true);
//        AddText(page, "Operator Signature", textTop, 1.05, 7.6, true);

//        AddText(page, "----------------------", lineTop, 7.30, 9.2, true);
//        AddText(page, "Driver Signature", textTop, 7.45, 7.6, true);

//        AddText(page, "----------------------", lineTop, 13.70, 9.2, true);
//        AddText(page, "Checked by Supervisor", textTop, 13.55, 7.6, true);
//    }

//    private static void AddFooter(FixedPage page)
//{
//    AddHorizontalRule(page, 12.45, 1.00, 19.60, 0.8);

//    AddText(
//        page,
//        "DESIGN BY: Research & Development Team at Hayleys Aventura (PVT) Ltd",
//        12.62,
//        1.30,
//        7.2,
//        true);

//    AddText(
//        page,
//        "CONTACT : 011-799 9777",
//        12.62,
//        16.60,
//        7.2,
//        true);
//}

//    // =========================================================
//    // WATERMARK
//    // =========================================================

//    private static void AddOriginalOrDuplicateWatermark(FixedPage page, TicketPrintRequest d)
//    {
//        var text = IsDuplicateCopy(d)
//            ? "DUPLICATE COPY"
//            : "ORIGINAL COPY";

//        var tb = new TextBlock
//        {
//            Text = text,
//            Width = 19.5 * CmToPx,
//            Height = 2.0 * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = 34,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = new SolidColorBrush(Color.FromArgb(32, 0, 0, 0)),
//            RenderTransformOrigin = new Point(0.5, 0.5),
//            RenderTransform = new RotateTransform(-18)
//        };

//        FixedPage.SetTop(tb, 5.40 * CmToPx);
//        FixedPage.SetLeft(tb, 1.00 * CmToPx);
//        page.Children.Add(tb);
//    }

//    // =========================================================
//    // LOW LEVEL DRAWING HELPERS
//    // =========================================================

//    private static void AddText(
//    FixedPage page,
//    string? text,
//    double topCm,
//    double leftCm,
//    double fs = 14,
//    bool bold = true)
//    {
//        var tb = new TextBlock
//        {
//            Text = ToPrintUpper(text), 
//            FontSize = fs,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black,
//            TextTrimming = TextTrimming.CharacterEllipsis,
//            MaxWidth = (TicketWidthCm - leftCm - 0.40) * CmToPx
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddWrappedText(
//    FixedPage page,
//    string? text,
//    double topCm,
//    double leftCm,
//    double widthCm,
//    double fs = 10,
//    bool bold = true,
//    double maxHeightCm = 0.75)
//    {
//        var tb = new TextBlock
//        {
//            Text = ToPrintUpper(text),
//            Width = widthCm * CmToPx,
//            MaxHeight = maxHeightCm * CmToPx,
//            TextWrapping = TextWrapping.Wrap,
//            TextTrimming = TextTrimming.CharacterEllipsis,
//            FontSize = fs,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddHorizontalRule(
//        FixedPage page,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double thicknessPx = 0.8)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }

//    // =========================================================
//    // VALUE HELPERS
//    // =========================================================

//    private static bool IsDuplicateCopy(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.CopyTag) &&
//               d.CopyTag.Trim().Equals("Duplicate Copy", StringComparison.OrdinalIgnoreCase);
//    }

//    private static string ToPrintUpper(string? value)
//    {
//        if (string.IsNullOrWhiteSpace(value))
//            return string.Empty;

//        var text = value.Trim().ToUpper(CultureInfo.CurrentCulture);

//        // Keep weight unit in standard lowercase format: kg
//        text = text.Replace(" KG", " kg", StringComparison.OrdinalIgnoreCase);

//        return text;
//    }

//    private static string BuildDirectionText(TicketPrintRequest d)
//    {
//        var direction = d.DirectionText?.Trim();

//        direction = direction switch
//        {
//            "GR" => "IN",
//            "GD" => "OUT",
//            _ => direction
//        };

//        if (string.IsNullOrWhiteSpace(d.DirectionSubType))
//            return direction ?? string.Empty;

//        return $"{direction} - {d.DirectionSubType.Trim()}";
//    }

//    private static string FirstRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.FirstWeightRemark)
//            ? d.FirstWeightRemark
//            : d.Remark ?? string.Empty;
//    }

//    private static string SecondRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.SecondWeightRemark)
//            ? d.SecondWeightRemark
//            : string.Empty;
//    }

//    private static string FormatWeight(string? value)
//    {
//        if (string.IsNullOrWhiteSpace(value))
//            return string.Empty;

//        var text = value.Trim();

//        if (text.Equals("-", StringComparison.OrdinalIgnoreCase))
//            return "-";

//        text = text.Replace("kg", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

//        if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ||
//            decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out parsed))
//        {
//            return $"{parsed:N0} kg";
//        }

//        return $"{text} kg";
//    }
//}





//using System.Globalization;
//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    private const double TicketWidthCm = 21.6;
//    private const double TicketHeightCm = 14.0;

//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        options.WidthCm = TicketWidthCm;
//        options.HeightCm = TicketHeightCm;

//        var page = new FixedPage
//        {
//            Width = TicketWidthCm * CmToPx,
//            Height = TicketHeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request);
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    // =========================================================
//    // SPLIT MODE
//    // =========================================================

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        // First print must print the full ticket layout,
//        // but without Date Out, 2nd Weight, Net Weight, and 2nd Remark values.
//        AddOriginalOrDuplicateWatermark(page, d);
//        AddCommonHeader(page, d);

//        AddFirstWeightDetails(page, d);

//        AddSecondWeightLabelsOnly(page);

//        AddSignatures(page);
//        AddFooter(page);
//    }

//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    {
//        // Second pass should ONLY fill empty areas on same paper.
//        // Do not print company/header/signatures/footer again.
//        AddSecondWeightValuesOnly(page, d);
//    }

//    // =========================================================
//    // FULL FINAL / REPRINT
//    // =========================================================

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddOriginalOrDuplicateWatermark(page, d);
//        AddCommonHeader(page, d);

//        AddFirstWeightDetails(page, d);
//        AddSecondWeightFull(page, d);

//        AddSignatures(page);
//        AddFooter(page);
//    }

//    // =========================================================
//    // COMMON HEADER
//    // =========================================================

//    private static void AddCommonHeader(FixedPage page, TicketPrintRequest d)
//    {
//        Add(d.CompanyName, 0.55, 1.30, 21, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
//            Add(d.CompanyAddress, 1.25, 1.30, 12.5, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyContact))
//            Add(d.CompanyContact, 1.75, 1.30, 10.5, true);

//        AddHRule(page, 2.30, 1.00, 19.60, 1.0);

//        Add("WEIGHBRIDGE TICKET", 0.80, 12.20, 15, true);

//        var copyText = IsDuplicateCopy(d) ? "DUPLICATE COPY" : "ORIGINAL COPY";
//        Add(copyText, 1.35, 17.10, 9.5, true);
//    }

//    // =========================================================
//    // FIRST WEIGHT DETAILS
//    // =========================================================

//    private static void AddFirstWeightDetails(FixedPage page, TicketPrintRequest d)
//    {
//        Add("Transaction No", 3.40, 1.30);
//        Add(":", 3.40, 5.00);
//        Add(d.TransactionNumber, 3.40, 5.50);

//        Add("Mode", 3.90, 1.30);
//        Add(":", 3.90, 5.00);
//        Add(BuildDirectionText(d), 3.90, 5.50);

//        Add("SUPPLIER", 4.40, 1.30);
//        Add(":", 4.40, 5.00);
//        Add(d.Supplier, 4.40, 5.50);

//        Add("VEHICLE NO", 4.90, 1.30);
//        Add(":", 4.90, 5.00);
//        Add(d.VehicleNumber, 4.90, 5.50);

//        Add("MATERIAL", 5.40, 1.30);
//        Add(":", 5.40, 5.00);
//        Add(d.Material, 5.40, 5.50);

//        Add("Transporter", 3.40, 11.80);
//        Add(":", 3.40, 16.00);
//        Add(d.Transporter, 3.40, 16.40);

//        Add("Driver", 3.90, 11.80);
//        Add(":", 3.90, 16.00);
//        Add(d.Driver, 3.90, 16.40);

//        Add("Date/Time IN", 4.40, 11.80);
//        Add(":", 4.40, 16.00);
//        Add(d.DateTimeInText, 4.40, 16.40, 12, true);

//        Add("1st Remark", 5.90, 1.30, 12, true);
//        Add(":", 5.90, 5.00, 12, true);
//        AddWrappedText(page, FirstRemark(d), 5.90, 5.50, 13.90, 10.5, true, 0.80);

//        Add("1st Weight", 7.15, 1.30, 16, true);
//        Add(":", 7.15, 5.00, 16, true);
//        Add(FormatWeight(d.FirstWeightText), 7.15, 5.50, 16, true);
//    }

//    // =========================================================
//    // SECOND WEIGHT DETAILS
//    // =========================================================

//    private static void AddSecondWeightLabelsOnly(FixedPage page)
//    {
//        Add("Date/Time OUT", 4.90, 11.80);
//        Add(":", 4.90, 16.00);

//        Add("2nd Weight", 7.95, 1.30, 16, true);
//        Add(":", 7.95, 5.00, 16, true);

//        Add("NET WEIGHT", 8.80, 1.30, 18, true);
//        Add(":", 8.80, 5.00, 18, true);

//        Add("2nd Remark", 10.20, 1.30, 12, true);
//        Add(":", 10.20, 5.00, 12, true);
//    }

//    private static void AddSecondWeightValuesOnly(FixedPage page, TicketPrintRequest d)
//    {
//        Add(d.DateTimeOutText, 4.90, 16.40, 12, true);

//        Add(FormatWeight(d.SecondWeightText), 7.95, 5.50, 16, true);

//        Add(FormatWeight(d.NetWeightText), 8.80, 5.50, 18, true);

//        AddWrappedText(page, SecondRemark(d), 10.20, 5.50, 13.90, 10.5, true, 0.90);
//    }

//    private static void AddSecondWeightFull(FixedPage page, TicketPrintRequest d)
//    {
//        Add("Date/Time OUT", 4.90, 11.80);
//        Add(":", 4.90, 16.00);
//        Add(d.DateTimeOutText, 4.90, 16.40, 12, true);

//        Add("2nd Weight", 7.95, 1.30, 16, true);
//        Add(":", 7.95, 5.00, 16, true);
//        Add(FormatWeight(d.SecondWeightText), 7.95, 5.50, 16, true);

//        Add("NET WEIGHT", 8.80, 1.30, 18, true);
//        Add(":", 8.80, 5.00, 18, true);
//        Add(FormatWeight(d.NetWeightText), 8.80, 5.50, 18, true);

//        Add("2nd Remark", 10.20, 1.30, 12, true);
//        Add(":", 10.20, 5.00, 12, true);
//        AddWrappedText(page, SecondRemark(d), 10.20, 5.50, 13.90, 10.5, true, 0.90);
//    }

//    // =========================================================
//    // SIGNATURES / FOOTER
//    // =========================================================

//    private static void AddSignatures(FixedPage page)
//    {
//        Add("----------------------", 11.85, 1.30, 11, true);
//        Add("Operator Signature", 12.25, 1.55, 9.5, true);

//        Add("----------------------", 11.85, 6.20, 11, true);
//        Add("Driver Signature", 12.25, 6.55, 9.5, true);

//        Add("----------------------", 11.85, 11.10, 11, true);
//        Add("Supplier Signature", 12.25, 11.35, 9.5, true);

//        Add("----------------------", 11.85, 16.00, 11, true);
//        Add("Security Officer", 12.25, 16.35, 9.5, true);
//    }

//    private static void AddFooter(FixedPage page)
//    {
//        AddHRule(page, 12.90, 1.00, 19.60, 0.8);

//        Add(
//            "DESIGN BY: Research & Development Team at Hayleys Aventura (PVT) Ltd",
//            13.10,
//            1.30,
//            9,
//            true);

//        Add("CONTACT : 011-799 9777", 13.10, 16.60, 9, true);
//    }

//    // =========================================================
//    // WATERMARK
//    // =========================================================

//    private static void AddOriginalOrDuplicateWatermark(FixedPage page, TicketPrintRequest d)
//    {
//        var text = IsDuplicateCopy(d) ? "DUPLICATE COPY" : "ORIGINAL COPY";

//        var tb = new TextBlock
//        {
//            Text = text,
//            Width = 19.5 * CmToPx,
//            Height = 2.0 * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = 34,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = new SolidColorBrush(Color.FromArgb(32, 0, 0, 0)),
//            RenderTransformOrigin = new Point(0.5, 0.5),
//            RenderTransform = new RotateTransform(-18)
//        };

//        FixedPage.SetTop(tb, 5.40 * CmToPx);
//        FixedPage.SetLeft(tb, 1.00 * CmToPx);
//        page.Children.Add(tb);
//    }

//    // =========================================================
//    // LOW LEVEL DRAWING HELPERS
//    // =========================================================

//    private static void Add(
//        string? text,
//        double topCm,
//        double leftCm,
//        double fs = 14,
//        bool bold = true)
//    {
//        // This overload is blocked intentionally.
//        // Use Add(page, ...) through the wrapper below.
//        throw new NotSupportedException("Use Add(page, text, topCm, leftCm).");
//    }

//    private static void Add(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double fs = 14,
//        bool bold = true)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            FontSize = fs,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black,
//            TextTrimming = TextTrimming.CharacterEllipsis
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    // Small helper so the layout section reads like your old code.
//    private static FixedPage? _currentPage;

//    private static void Add(string? text, double topCm, double leftCm, double fs, bool bold, FixedPage page)
//    {
//        Add(page, text, topCm, leftCm, fs, bold);
//    }

//    private static void AddHRule(FixedPage page, double topCm, double leftCm, double widthCm, double thicknessPx = 0.8)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }

//    private static void AddWrappedText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double fs = 10,
//        bool bold = true,
//        double maxHeightCm = 0.75)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            MaxHeight = maxHeightCm * CmToPx,
//            TextWrapping = TextWrapping.Wrap,
//            TextTrimming = TextTrimming.CharacterEllipsis,
//            FontSize = fs,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    // =========================================================
//    // VALUE HELPERS
//    // =========================================================

//    private static bool IsDuplicateCopy(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.CopyTag) &&
//               d.CopyTag.Trim().Equals("Duplicate Copy", StringComparison.OrdinalIgnoreCase);
//    }

//    private static string BuildDirectionText(TicketPrintRequest d)
//    {
//        var direction = d.DirectionText?.Trim();

//        direction = direction switch
//        {
//            "GR" => "IN",
//            "GD" => "OUT",
//            _ => direction
//        };

//        if (string.IsNullOrWhiteSpace(d.DirectionSubType))
//            return direction ?? string.Empty;

//        return $"{direction} - {d.DirectionSubType.Trim()}";
//    }

//    private static string FirstRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.FirstWeightRemark)
//            ? d.FirstWeightRemark
//            : d.Remark ?? string.Empty;
//    }

//    private static string SecondRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.SecondWeightRemark)
//            ? d.SecondWeightRemark
//            : string.Empty;
//    }

//    private static string FormatWeight(string? value)
//    {
//        if (string.IsNullOrWhiteSpace(value))
//            return string.Empty;

//        var text = value.Trim();

//        if (text.Equals("-", StringComparison.OrdinalIgnoreCase))
//            return "-";

//        text = text.Replace("kg", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

//        if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ||
//            decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out parsed))
//        {
//            return $"{parsed:N0} kg";
//        }

//        return $"{text} kg";
//    }
//}




//using System.Globalization;
//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    private const double PageWidthCm = 21.6;
//    private const double PageHeightCm = 14.0;

//    private const double LeftCm = 0.75;
//    private const double RightCm = 11.05;
//    private const double ContentWidthCm = 20.10;

//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        options.WidthCm = PageWidthCm;
//        options.HeightCm = PageHeightCm;

//        var page = new FixedPage
//        {
//            Width = options.WidthCm * CmToPx,
//            Height = options.HeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request);
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    // =========================================================
//    // SPLIT MODE
//    // First print = full ticket layout without second weight data.
//    // Second print = only second weight data on same exact places.
//    // =========================================================

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        AddCopyWatermark(page, d);

//        AddTicketFrame(page);
//        AddHeader(page, d, "WEIGHBRIDGE TICKET");

//        AddFirstWeightSection(page, d);
//        AddSecondWeightSectionLabelsOnly(page);

//        AddSignatureRow(page, 12.10);
//        AddFooter(page, d, 13.20);
//    }

//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    {
//        // Important:
//        // Do not print header, watermark, frame, first weight data, signatures, or footer here.
//        // This pass only fills the blank second-weight fields on the same physical ticket.
//        AddSecondWeightValuesOnly(page, d);
//    }

//    // =========================================================
//    // FULL FINAL / REPRINT
//    // =========================================================

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddCopyWatermark(page, d);

//        AddTicketFrame(page);
//        AddHeader(page, d, "WEIGHBRIDGE TICKET");

//        AddFirstWeightSection(page, d);
//        AddSecondWeightSectionFull(page, d);

//        AddSignatureRow(page, 12.10);
//        AddFooter(page, d, 13.20);
//    }

//    // =========================================================
//    // MAIN SECTIONS
//    // =========================================================

//    private static void AddFirstWeightSection(FixedPage page, TicketPrintRequest d)
//    {
//        AddSectionTitle(page, "1ST WEIGHT DETAILS", 2.10, LeftCm);

//        AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.65, LeftCm);
//        AddInfoRow(page, "Mode", BuildDirectionText(d), 3.20, LeftCm);
//        AddInfoRow(page, "Vehicle No", d.VehicleNumber, 3.75, LeftCm);
//        AddInfoRow(page, "Supplier", d.Supplier, 4.30, LeftCm);
//        AddInfoRow(page, "Material", d.Material, 4.85, LeftCm);
//        AddInfoRow(page, "Transporter", d.Transporter, 5.40, LeftCm);
//        AddInfoRow(page, "Driver", d.Driver, 5.95, LeftCm);
//        AddInfoRow(page, "Date In", d.DateTimeInText, 6.50, LeftCm);

//        AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 7.10, LeftCm, 8.95, 1.05);

//        AddWeightBox(page, "1ST WEIGHT", d.FirstWeightText, 8.45, LeftCm, 8.95);
//    }

//    private static void AddSecondWeightSectionLabelsOnly(FixedPage page)
//    {
//        AddSectionTitle(page, "2ND WEIGHT DETAILS", 2.10, RightCm);

//        AddInfoRow(page, "Date Out", string.Empty, 2.65, RightCm);
//        AddInfoRow(page, "2nd Weight", string.Empty, 3.30, RightCm);
//        AddInfoRow(page, "Net Weight", string.Empty, 3.95, RightCm);

//        AddWrappedInfoRow(page, "2nd Remark", string.Empty, 4.60, RightCm, 8.95, 1.10);

//        AddWeightBox(page, "NET WEIGHT", string.Empty, 6.15, RightCm, 8.95);
//    }

//    private static void AddSecondWeightSectionFull(FixedPage page, TicketPrintRequest d)
//    {
//        AddSectionTitle(page, "2ND WEIGHT DETAILS", 2.10, RightCm);

//        AddInfoRow(page, "Date Out", d.DateTimeOutText, 2.65, RightCm);
//        AddInfoRow(page, "2nd Weight", FormatWeight(d.SecondWeightText), 3.30, RightCm);
//        AddInfoRow(page, "Net Weight", FormatWeight(d.NetWeightText), 3.95, RightCm);

//        AddWrappedInfoRow(page, "2nd Remark", SecondRemark(d), 4.60, RightCm, 8.95, 1.10);

//        AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 6.15, RightCm, 8.95);
//    }

//    private static void AddSecondWeightValuesOnly(FixedPage page, TicketPrintRequest d)
//    {
//        AddValueOnly(page, d.DateTimeOutText, 2.65, RightCm + 2.55, 6.05, 9.5);
//        AddValueOnly(page, FormatWeight(d.SecondWeightText), 3.30, RightCm + 2.55, 6.05, 9.5);
//        AddValueOnly(page, FormatWeight(d.NetWeightText), 3.95, RightCm + 2.55, 6.05, 9.5);

//        AddWrappedText(page, SecondRemark(d), 4.60, RightCm + 2.55, 6.05, 8.5, false, 1.10);

//        AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 6.15, RightCm, 8.95);
//    }

//    // =========================================================
//    // HEADER / FRAME / WATERMARK
//    // =========================================================

//    private static void AddTicketFrame(FixedPage page)
//    {
//        var border = new Border
//        {
//            Width = ContentWidthCm * CmToPx,
//            Height = 12.95 * CmToPx,
//            BorderBrush = Brushes.Black,
//            BorderThickness = new Thickness(1.2),
//            CornerRadius = new CornerRadius(5),
//            Background = Brushes.Transparent
//        };

//        FixedPage.SetLeft(border, 0.70 * CmToPx);
//        FixedPage.SetTop(border, 0.40 * CmToPx);
//        page.Children.Add(border);

//        AddHorizontalRule(page, 1.95, 0.70, ContentWidthCm, 1.1);

//        var middleLine = new Rectangle
//        {
//            Width = 1.0,
//            Height = 9.75 * CmToPx,
//            Fill = Brushes.Black
//        };

//        FixedPage.SetLeft(middleLine, 10.70 * CmToPx);
//        FixedPage.SetTop(middleLine, 2.05 * CmToPx);
//        page.Children.Add(middleLine);
//    }

//    private static void AddHeader(FixedPage page, TicketPrintRequest d, string title)
//    {
//        AddCenteredText(page, d.CompanyName, 0.55, PageWidthCm, 15.5, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
//            AddCenteredText(page, d.CompanyAddress, 1.05, PageWidthCm, 8.2, false);

//        if (!string.IsNullOrWhiteSpace(d.CompanyContact))
//            AddCenteredText(page, d.CompanyContact, 1.38, PageWidthCm, 8.0, false);

//        AddText(page, title, 1.42, 0.95, 10.5, true);

//        if (IsDuplicateCopy(d))
//            AddText(page, "DUPLICATE COPY", 1.42, 17.00, 9.5, true);
//        else
//            AddText(page, "ORIGINAL COPY", 1.42, 17.10, 9.5, true);
//    }

//    private static void AddCopyWatermark(FixedPage page, TicketPrintRequest d)
//    {
//        var text = IsDuplicateCopy(d) ? "DUPLICATE COPY" : "ORIGINAL COPY";

//        var tb = new TextBlock
//        {
//            Text = text,
//            Width = 20.0 * CmToPx,
//            Height = 2.0 * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = 42,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = new SolidColorBrush(Color.FromArgb(34, 0, 0, 0)),
//            RenderTransformOrigin = new Point(0.5, 0.5),
//            RenderTransform = new RotateTransform(-18)
//        };

//        FixedPage.SetTop(tb, 5.70 * CmToPx);
//        FixedPage.SetLeft(tb, 0.80 * CmToPx);
//        page.Children.Add(tb);
//    }

//    // =========================================================
//    // COMMON UI HELPERS
//    // =========================================================

//    private static void AddSectionTitle(FixedPage page, string text, double topCm, double leftCm)
//    {
//        var border = new Border
//        {
//            Width = 8.95 * CmToPx,
//            Height = 0.45 * CmToPx,
//            Background = Brushes.Black,
//            Child = new TextBlock
//            {
//                Text = text,
//                Foreground = Brushes.White,
//                FontWeight = FontWeights.Bold,
//                FontSize = 8.5,
//                FontFamily = new FontFamily("Segoe UI"),
//                VerticalAlignment = VerticalAlignment.Center,
//                Margin = new Thickness(7, 0, 0, 0)
//            }
//        };

//        FixedPage.SetTop(border, topCm * CmToPx);
//        FixedPage.SetLeft(border, leftCm * CmToPx);
//        page.Children.Add(border);
//    }

//    private static void AddInfoRow(
//        FixedPage page,
//        string label,
//        string? value,
//        double topCm,
//        double leftCm)
//    {
//        AddText(page, label, topCm, leftCm, 9.2, true);
//        AddText(page, ":", topCm, leftCm + 2.25, 9.2, true);
//        AddWrappedText(page, value, topCm, leftCm + 2.55, 6.05, 9.2, false, 0.45);
//    }

//    private static void AddWrappedInfoRow(
//        FixedPage page,
//        string label,
//        string? value,
//        double topCm,
//        double leftCm,
//        double totalWidthCm,
//        double heightCm)
//    {
//        AddText(page, label, topCm, leftCm, 8.7, true);
//        AddText(page, ":", topCm, leftCm + 2.25, 8.7, true);
//        AddWrappedText(page, value, topCm, leftCm + 2.55, totalWidthCm - 2.75, 8.5, false, heightCm);
//    }

//    private static void AddWeightBox(
//        FixedPage page,
//        string label,
//        string? value,
//        double topCm,
//        double leftCm,
//        double widthCm)
//    {
//        var border = new Border
//        {
//            Width = widthCm * CmToPx,
//            Height = 1.15 * CmToPx,
//            BorderBrush = Brushes.Black,
//            BorderThickness = new Thickness(1.3),
//            CornerRadius = new CornerRadius(4),
//            Background = Brushes.White,
//            Child = new Grid
//            {
//                ColumnDefinitions =
//                {
//                    new ColumnDefinition { Width = new GridLength(3.6, GridUnitType.Star) },
//                    new ColumnDefinition { Width = new GridLength(4.8, GridUnitType.Star) }
//                }
//            }
//        };

//        var grid = (Grid)border.Child;

//        var labelBlock = new TextBlock
//        {
//            Text = label,
//            FontSize = 13,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            VerticalAlignment = VerticalAlignment.Center,
//            Margin = new Thickness(10, 0, 0, 0),
//            Foreground = Brushes.Black
//        };

//        var valueBlock = new TextBlock
//        {
//            Text = FormatWeight(value),
//            FontSize = 17,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            VerticalAlignment = VerticalAlignment.Center,
//            HorizontalAlignment = HorizontalAlignment.Right,
//            Margin = new Thickness(0, 0, 12, 0),
//            Foreground = Brushes.Black
//        };

//        Grid.SetColumn(labelBlock, 0);
//        Grid.SetColumn(valueBlock, 1);

//        grid.Children.Add(labelBlock);
//        grid.Children.Add(valueBlock);

//        FixedPage.SetTop(border, topCm * CmToPx);
//        FixedPage.SetLeft(border, leftCm * CmToPx);
//        page.Children.Add(border);
//    }

//    private static void AddSignatureRow(FixedPage page, double topCm)
//    {
//        const double startLeft = 1.20;
//        const double gap = 4.85;

//        AddSignature(page, "Operator", topCm, startLeft);
//        AddSignature(page, "Driver", topCm, startLeft + gap);
//        AddSignature(page, "Supplier", topCm, startLeft + gap * 2);
//        AddSignature(page, "Security", topCm, startLeft + gap * 3);
//    }

//    private static void AddSignature(FixedPage page, string label, double topCm, double leftCm)
//    {
//        AddText(page, "....................", topCm, leftCm, 8.2, false);
//        AddText(page, label, topCm + 0.35, leftCm + 0.45, 7.5, false);
//    }

//    private static void AddFooter(FixedPage page, TicketPrintRequest d, double topCm)
//    {
//        AddHorizontalRule(page, topCm - 0.12, 0.70, ContentWidthCm, 0.8);

//        AddCenteredText(
//            page,
//            "Design By R&D Department, TNM Division, Hayleys Aventura (Pvt) Ltd",
//            topCm,
//            PageWidthCm,
//            6.5,
//            false);
//    }

//    private static void AddText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double fontSize = 9,
//        bool bold = false)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddValueOnly(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double fontSize = 9)
//    {
//        AddWrappedText(page, text, topCm, leftCm, widthCm, fontSize, false, 0.45);
//    }

//    private static void AddWrappedText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double fontSize = 9,
//        bool bold = false,
//        double maxHeightCm = 0.6)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            MaxHeight = maxHeightCm * CmToPx,
//            TextWrapping = TextWrapping.Wrap,
//            TextTrimming = TextTrimming.CharacterEllipsis,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddCenteredText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double widthCm,
//        double fontSize = 9,
//        bool bold = false)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black,
//            TextTrimming = TextTrimming.CharacterEllipsis
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, 0);
//        page.Children.Add(tb);
//    }

//    private static void AddHorizontalRule(
//        FixedPage page,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double thicknessPx = 1.0)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }

//    // =========================================================
//    // VALUE HELPERS
//    // =========================================================

//    private static bool IsDuplicateCopy(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.CopyTag) &&
//               d.CopyTag.Trim().Equals("Duplicate Copy", StringComparison.OrdinalIgnoreCase);
//    }

//    private static string BuildDirectionText(TicketPrintRequest d)
//    {
//        var direction = d.DirectionText?.Trim();

//        direction = direction switch
//        {
//            "GR" => "IN",
//            "GD" => "OUT",
//            _ => direction
//        };

//        if (string.IsNullOrWhiteSpace(d.DirectionSubType))
//            return direction ?? string.Empty;

//        return $"{direction} - {d.DirectionSubType.Trim()}";
//    }

//    private static string FirstRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.FirstWeightRemark)
//            ? d.FirstWeightRemark
//            : d.Remark ?? string.Empty;
//    }

//    private static string SecondRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.SecondWeightRemark)
//            ? d.SecondWeightRemark
//            : string.Empty;
//    }

//    private static string FormatWeight(string? value)
//    {
//        if (string.IsNullOrWhiteSpace(value))
//            return string.Empty;

//        var text = value.Trim();

//        if (text.Equals("-", StringComparison.OrdinalIgnoreCase))
//            return "-";

//        text = text.Replace("kg", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

//        if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ||
//            decimal.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out parsed))
//        {
//            return $"{parsed:N0} kg";
//        }

//        return $"{text} kg";
//    }
//}




//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        var page = new FixedPage
//        {
//            Width = options.WidthCm * CmToPx,
//            Height = options.HeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        if (IsDuplicateCopy(request))
//            AddDuplicateCopyWatermark(page);

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request);
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d, "FIRST WEIGHT SLIP");

//        AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.35);
//        AddInfoRow(page, "Mode", BuildDirectionText(d), 2.90);
//        AddInfoRow(page, "Vehicle", d.VehicleNumber, 3.45);
//        AddInfoRow(page, "Supplier", d.Supplier, 4.00);
//        AddInfoRow(page, "Material", d.Material, 4.55);
//        AddInfoRow(page, "Transporter", d.Transporter, 5.10);
//        AddInfoRow(page, "Driver", d.Driver, 5.65);
//        AddInfoRow(page, "Date In", d.DateTimeInText, 6.20);

//        AddWeightBox(page, "1ST WEIGHT", d.FirstWeightText, 7.05);

//        AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 8.40, 0.75);

//        AddText(page, "Date Out", 8.40, 0.65, 8.5, true);
//        AddText(page, ":", 8.40, 2.75, 8.5, true);

//        AddText(page, "2nd Weight", 9.15, 1.20, 11.5, true);
//        AddText(page, ":", 9.15, 4.85, 11.5, true);

//        AddText(page, "NET WEIGHT", 10.05, 1.20, 11.5, true);

//        AddText(page, "2nd Remark", 11.25, 0.65, 8.5, true);
//        AddText(page, ":", 11.25, 2.75, 8.5, true);

//        AddSignatureRow(page, 12.35);
//        AddFooter(page, d, 13.45);
//    }

//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    {
//        AddInfoRow(page, "Date Out", d.DateTimeOutText, 8.40);

//        AddWeightLine(page, "2nd Weight", d.SecondWeightText, 9.15);
//        AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 9.90);

//        AddWrappedInfoRow(page, "2nd Remark", SecondRemark(d), 11.25, 0.85);
//    }

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d, "WEIGHBRIDGE TICKET");

//        AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.35);
//        AddInfoRow(page, "Mode", BuildDirectionText(d), 2.90);
//        AddInfoRow(page, "Vehicle", d.VehicleNumber, 3.45);
//        AddInfoRow(page, "Supplier", d.Supplier, 4.00);
//        AddInfoRow(page, "Material", d.Material, 4.55);
//        AddInfoRow(page, "Transporter", d.Transporter, 5.10);
//        AddInfoRow(page, "Driver", d.Driver, 5.65);
//        AddInfoRow(page, "Date In", d.DateTimeInText, 6.20);
//        AddInfoRow(page, "Date Out", d.DateTimeOutText, 6.75);

//        AddWeightLine(page, "1st Weight", d.FirstWeightText, 7.65);
//        AddWeightLine(page, "2nd Weight", d.SecondWeightText, 8.40);
//        AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 9.20);

//        AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 10.70, 0.9);
//        AddWrappedInfoRow(page, "2nd Remark", SecondRemark(d), 11.50, 0.9);

//        AddSignatureRow(page, 12.45);
//        AddFooter(page, d, 13.45);
//    }

//    private static bool IsDuplicateCopy(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.CopyTag) &&
//               d.CopyTag.Trim().Equals("Duplicate Copy", StringComparison.OrdinalIgnoreCase);
//    }

//    private static string BuildDirectionText(TicketPrintRequest d)
//    {
//        var direction = d.DirectionText?.Trim();

//        direction = direction switch
//        {
//            "GR" => "IN",
//            "GD" => "OUT",
//            _ => direction
//        };

//        if (string.IsNullOrWhiteSpace(d.DirectionSubType))
//            return direction ?? string.Empty;

//        return $"{direction} - {d.DirectionSubType.Trim()}";
//    }

//    private static string FirstRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.FirstWeightRemark)
//            ? d.FirstWeightRemark
//            : d.Remark;
//    }

//    private static string SecondRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.SecondWeightRemark)
//            ? d.SecondWeightRemark
//            : string.Empty;
//    }

//    //private static void AddHeader(FixedPage page, TicketPrintRequest d, string title)
//    //{
//    //    AddCenteredText(page, d.CompanyName, 0.30, 10.2, 16, true);

//    //    if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
//    //        AddCenteredText(page, d.CompanyAddress, 0.88, 10.2, 8.5, false);

//    //    if (!string.IsNullOrWhiteSpace(d.CompanyContact))
//    //        AddCenteredText(page, d.CompanyContact, 1.25, 10.2, 8.2, false);

//    //    AddCenteredText(page, title, 1.68, 10.2, 11.5, true);

//    //    if (!string.IsNullOrWhiteSpace(d.CopyTag))
//    //    {
//    //        var copyTag = IsDuplicateCopy(d) ? "DUPLICATE COPY" : d.CopyTag.Trim();

//    //        AddText(page, copyTag, 1.68, 8.10, 8.8, true);
//    //    }

//    //    AddHorizontalRule(page, 2.15, 0.45, 10.1, 1.2);
//    //}

//    private static void AddHeader(FixedPage page, TicketPrintRequest d, string title)
//    {
//        AddCenteredText(page, d.CompanyName, 0.30, 10.2, 16, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
//            AddCenteredText(page, d.CompanyAddress, 0.88, 10.2, 8.5, false);

//        if (!string.IsNullOrWhiteSpace(d.CompanyContact))
//            AddCenteredText(page, d.CompanyContact, 1.25, 10.2, 8.2, false);

//        AddCenteredText(page, title, 1.68, 10.2, 11.5, true);

//        if (IsDuplicateCopy(d))
//        {
//            AddText(page, "DUPLICATE COPY", 1.68, 7.45, 9.5, true);
//        }

//        AddHorizontalRule(page, 2.15, 0.45, 10.1, 1.2);
//    }

//    private static void AddInfoRow(FixedPage page, string label, string? value, double topCm)
//    {
//        AddText(page, label, topCm, 0.65, 9.5, true);
//        AddText(page, ":", topCm, 2.95, 9.5, true);
//        AddWrappedText(page, value, topCm, 3.25, 7.10, 9.5, false, 0.48);
//    }

//    private static void AddWrappedInfoRow(
//        FixedPage page,
//        string label,
//        string? value,
//        double topCm,
//        double heightCm)
//    {
//        AddText(page, label, topCm, 0.65, 8.7, true);
//        AddText(page, ":", topCm, 2.95, 8.7, true);

//        AddWrappedText(
//            page,
//            value,
//            topCm,
//            3.25,
//            7.10,
//            8.5,
//            false,
//            heightCm);
//    }

//    private static void AddDuplicateCopyWatermark(FixedPage page)
//    {
//        var tb = new TextBlock
//        {
//            Text = "DUPLICATE COPY",
//            Width = 10.4 * CmToPx,
//            Height = 2.0 * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = 30,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0)),
//            RenderTransformOrigin = new Point(0.5, 0.5),
//            RenderTransform = new RotateTransform(-28)
//        };

//        FixedPage.SetTop(tb, 6.30 * CmToPx);
//        FixedPage.SetLeft(tb, 0.10 * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddWeightLine(FixedPage page, string label, string? value, double topCm)
//    {
//        AddText(page, label, topCm, 1.20, 12.0, true);
//        AddText(page, ":", topCm, 4.95, 12.0, true);
//        AddText(page, FormatWeight(value), topCm, 5.40, 12.5, true);
//    }

//    private static void AddWeightBox(FixedPage page, string label, string? value, double topCm)
//    {
//        var border = new Border
//        {
//            Width = 9.9 * CmToPx,
//            Height = 1.25 * CmToPx,
//            BorderBrush = Brushes.Black,
//            BorderThickness = new Thickness(1.2),
//            CornerRadius = new CornerRadius(4),
//            Background = Brushes.White,
//            Child = new Grid
//            {
//                ColumnDefinitions =
//                {
//                    new ColumnDefinition { Width = new GridLength(3.8, GridUnitType.Star) },
//                    new ColumnDefinition { Width = new GridLength(5.2, GridUnitType.Star) }
//                }
//            }
//        };

//        var grid = (Grid)border.Child;

//        var labelBlock = new TextBlock
//        {
//            Text = label,
//            FontSize = 14,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            VerticalAlignment = VerticalAlignment.Center,
//            Margin = new Thickness(12, 0, 0, 0),
//            Foreground = Brushes.Black
//        };

//        var valueBlock = new TextBlock
//        {
//            Text = FormatWeight(value),
//            FontSize = 17,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            VerticalAlignment = VerticalAlignment.Center,
//            HorizontalAlignment = HorizontalAlignment.Right,
//            Margin = new Thickness(0, 0, 14, 0),
//            Foreground = Brushes.Black
//        };

//        Grid.SetColumn(labelBlock, 0);
//        Grid.SetColumn(valueBlock, 1);

//        grid.Children.Add(labelBlock);
//        grid.Children.Add(valueBlock);

//        FixedPage.SetTop(border, topCm * CmToPx);
//        FixedPage.SetLeft(border, 0.55 * CmToPx);
//        page.Children.Add(border);
//    }

//    private static string FormatWeight(string? value)
//    {
//        if (string.IsNullOrWhiteSpace(value))
//            return string.Empty;

//        var text = value.Trim();

//        if (text.EndsWith("kg", StringComparison.OrdinalIgnoreCase))
//            return text;

//        return $"{text} kg";
//    }

//    private static void AddSignatureRow(FixedPage page, double topCm)
//    {
//        AddText(page, "................", topCm, 0.75, 8.2, false);
//        AddText(page, "Operator", topCm + 0.35, 1.12, 7.6, false);

//        AddText(page, "................", topCm, 4.10, 8.2, false);
//        AddText(page, "Driver", topCm + 0.35, 4.65, 7.6, false);

//        AddText(page, "................", topCm, 7.40, 8.2, false);
//        AddText(page, "Security", topCm + 0.35, 7.85, 7.6, false);
//    }

//    private static void AddFooter(FixedPage page, TicketPrintRequest d, double topCm)
//    {
//        AddHorizontalRule(page, topCm - 0.18, 0.45, 10.1, 0.9);
//        AddCenteredText(page, "Design By R&D Department, TNM Division, Hayleys Aventura (Pvt) Ltd", topCm, 10.2, 6.4, false);
//    }

//    private static void AddText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double fontSize = 9,
//        bool bold = false)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddWrappedText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double fontSize = 9,
//        bool bold = false,
//        double maxHeightCm = 0.6)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            MaxHeight = maxHeightCm * CmToPx,
//            TextWrapping = TextWrapping.Wrap,
//            TextTrimming = TextTrimming.CharacterEllipsis,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddCenteredText(
//        FixedPage page,
//        string? text,
//        double topCm,
//        double widthCm,
//        double fontSize = 9,
//        bool bold = false)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black,
//            TextTrimming = TextTrimming.CharacterEllipsis
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, 0.4 * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddHorizontalRule(
//        FixedPage page,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double thicknessPx = 1.0)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }
//}













//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        var page = new FixedPage
//        {
//            Width = options.WidthCm * CmToPx,
//            Height = options.HeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request);
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    //private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    //{
//    //    AddHeader(page, d, "FIRST WEIGHT SLIP");

//    //    AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.45);
//    //    AddInfoRow(page, "Mode", BuildDirectionText(d), 2.95);
//    //    AddInfoRow(page, "Vehicle", d.VehicleNumber, 3.45);
//    //    AddInfoRow(page, "Supplier", d.Supplier, 3.95);
//    //    AddInfoRow(page, "Material", d.Material, 4.45);
//    //    AddInfoRow(page, "Transporter", d.Transporter, 4.95);
//    //    AddInfoRow(page, "Driver", d.Driver, 5.45);
//    //    AddInfoRow(page, "Date In", d.DateTimeInText, 5.95);

//    //    AddWeightBox(page, "1ST WEIGHT", d.FirstWeightText, 6.75);

//    //    AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 8.45, 2.1);

//    //    AddSignatureRow(page, 11.45);
//    //    AddFooter(page, d, 13.15);
//    //}

//    //private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    //{
//    //    AddHeader(page, d, "FINAL WEIGHT SLIP");

//    //    AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.45);
//    //    AddInfoRow(page, "Mode", BuildDirectionText(d), 2.95);
//    //    AddInfoRow(page, "Vehicle", d.VehicleNumber, 3.45);
//    //    AddInfoRow(page, "Date Out", d.DateTimeOutText, 3.95);

//    //    AddWeightLine(page, "1st Weight", d.FirstWeightText, 5.05);
//    //    AddWeightLine(page, "2nd Weight", d.SecondWeightText, 5.75);
//    //    AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 6.55);

//    //    AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 8.20, 1.4);
//    //    AddWrappedInfoRow(page, "2nd Remark", SecondRemark(d), 9.65, 1.4);

//    //    AddSignatureRow(page, 11.45);
//    //    AddFooter(page, d, 13.15);
//    //}

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d, "FIRST WEIGHT SLIP");

//        AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.45);
//        AddInfoRow(page, "Mode", BuildDirectionText(d), 2.95);
//        AddInfoRow(page, "Vehicle", d.VehicleNumber, 3.45);
//        AddInfoRow(page, "Supplier", d.Supplier, 3.95);
//        AddInfoRow(page, "Material", d.Material, 4.45);
//        AddInfoRow(page, "Transporter", d.Transporter, 4.95);
//        AddInfoRow(page, "Driver", d.Driver, 5.45);
//        AddInfoRow(page, "Date In", d.DateTimeInText, 5.95);

//        AddWeightBox(page, "1ST WEIGHT", d.FirstWeightText, 6.75);

//        AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 8.15, 0.70);

//        // Reserved area for second pass:
//        AddText(page, "Date Out", 8.15, 0.65, 7.4, true);
//        AddText(page, ":", 8.15, 2.75, 7.4, true);

//        AddText(page, "2nd Weight", 8.90, 1.20, 10.5, true);
//        AddText(page, ":", 8.90, 4.85, 10.5, true);

//        AddText(page, "NET WEIGHT", 9.82, 1.20, 10.5, true);

//        AddText(page, "2nd Remark", 11.10, 0.65, 7.4, true);
//        AddText(page, ":", 11.10, 2.75, 7.4, true);

//        AddSignatureRow(page, 12.20);
//        AddFooter(page, d, 13.35);
//    }

//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    {
//        // TRUE SPLIT MODE:
//        // This does NOT print header/details again.
//        // It only prints final-weight fields into the reserved lower section
//        // of the already printed first-weight ticket.

//        AddInfoRow(page, "Date Out", d.DateTimeOutText, 8.15);

//        AddWeightLine(page, "2nd Weight", d.SecondWeightText, 8.90);
//        AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 9.65);

//        AddWrappedInfoRow(page, "2nd Remark", SecondRemark(d), 11.10, 0.85);
//    }

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d, "WEIGHBRIDGE TICKET");

//        AddInfoRow(page, "Ticket No", d.TransactionNumber, 2.35);
//        AddInfoRow(page, "Mode", BuildDirectionText(d), 2.85);
//        AddInfoRow(page, "Vehicle", d.VehicleNumber, 3.35);
//        AddInfoRow(page, "Supplier", d.Supplier, 3.85);
//        AddInfoRow(page, "Material", d.Material, 4.35);
//        AddInfoRow(page, "Transporter", d.Transporter, 4.85);
//        AddInfoRow(page, "Driver", d.Driver, 5.35);
//        AddInfoRow(page, "Date In", d.DateTimeInText, 5.85);
//        AddInfoRow(page, "Date Out", d.DateTimeOutText, 6.35);

//        AddWeightLine(page, "1st Weight", d.FirstWeightText, 7.15);
//        AddWeightLine(page, "2nd Weight", d.SecondWeightText, 7.85);
//        AddWeightBox(page, "NET WEIGHT", d.NetWeightText, 8.60);

//        AddWrappedInfoRow(page, "1st Remark", FirstRemark(d), 10.25, 1.0);
//        AddWrappedInfoRow(page, "2nd Remark", SecondRemark(d), 11.20, 1.0);

//        AddSignatureRow(page, 12.20);
//        AddFooter(page, d, 13.35);
//    }

//    private static string BuildDirectionText(TicketPrintRequest d)
//    {
//        var direction = d.DirectionText?.Trim();

//        direction = direction switch
//        {
//            "GR" => "IN",
//            "GD" => "OUT",
//            _ => direction
//        };

//        if (string.IsNullOrWhiteSpace(d.DirectionSubType))
//            return direction ?? string.Empty;

//        return $"{direction} - {d.DirectionSubType.Trim()}";
//    }

//    private static string FirstRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.FirstWeightRemark)
//            ? d.FirstWeightRemark
//            : d.Remark;
//    }

//    private static string SecondRemark(TicketPrintRequest d)
//    {
//        return !string.IsNullOrWhiteSpace(d.SecondWeightRemark)
//            ? d.SecondWeightRemark
//            : string.Empty;
//    }

//    private static void AddHeader(FixedPage page, TicketPrintRequest d, string title)
//    {
//        AddCenteredText(page, d.CompanyName, 0.35, 10.2, 13, true);

//        if (!string.IsNullOrWhiteSpace(d.CompanyAddress))
//            AddCenteredText(page, d.CompanyAddress, 0.88, 10.2, 7.5, false);

//        if (!string.IsNullOrWhiteSpace(d.CompanyContact))
//            AddCenteredText(page, d.CompanyContact, 1.23, 10.2, 7.2, false);

//        AddCenteredText(page, title, 1.68, 10.2, 9.5, true);

//        //if (!string.IsNullOrWhiteSpace(d.CopyTag))
//        //    AddText(page, d.CopyTag, 1.65, 9.0, 7.2, true);

//        if (!string.IsNullOrWhiteSpace(d.CopyTag))
//        {
//            var copyTag = d.CopyTag.Trim();

//            if (copyTag.Equals("Duplicate Copy", StringComparison.OrdinalIgnoreCase))
//            {
//                AddDuplicateCopyWatermark(page);
//                AddText(page, copyTag, 1.65, 8.35, 8.0, true);
//            }
//            else
//            {
//                AddText(page, copyTag, 1.65, 9.0, 7.2, true);
//            }
//        }


//        AddHorizontalRule(page, 2.12, 0.45, 10.1, 1);
//    }

//    private static void AddInfoRow(FixedPage page, string label, string value, double topCm)
//    {
//        AddText(page, label, topCm, 0.65, 8.2, true);
//        AddText(page, ":", topCm, 2.75, 8.2, true);
//        AddWrappedText(page, value, topCm, 3.0, 7.45, 8.2, false, 0.45);
//    }

//    private static void AddWrappedInfoRow(
//        FixedPage page,
//        string label,
//        string value,
//        double topCm,
//        double heightCm)
//    {
//        AddText(page, label, topCm, 0.65, 7.4, true);
//        AddText(page, ":", topCm, 2.75, 7.4, true);

//        AddWrappedText(
//            page,
//            value,
//            topCm,
//            3.0,
//            7.45,
//            7.2,
//            false,
//            heightCm);
//    }

//    private static void AddDuplicateCopyWatermark(FixedPage page)
//    {
//        var tb = new TextBlock
//        {
//            Text = "DUPLICATE COPY",
//            Width = 10.0 * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = 24,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = new SolidColorBrush(Color.FromArgb(35, 0, 0, 0)),
//            RenderTransformOrigin = new Point(0.5, 0.5),
//            RenderTransform = new RotateTransform(-28)
//        };

//        FixedPage.SetTop(tb, 6.2 * CmToPx);
//        FixedPage.SetLeft(tb, 0.35 * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddWeightLine(FixedPage page, string label, string value, double topCm)
//    {
//        AddText(page, label, topCm, 1.20, 10.5, true);
//        AddText(page, ":", topCm, 4.85, 10.5, true);
//        AddText(page, $"{value} kg", topCm, 5.30, 11.0, true);
//    }

//    private static void AddWeightBox(FixedPage page, string label, string value, double topCm)
//    {
//        var border = new Border
//        {
//            Width = 9.9 * CmToPx,
//            Height = 1.15 * CmToPx,
//            BorderBrush = Brushes.Black,
//            BorderThickness = new Thickness(1),
//            CornerRadius = new CornerRadius(4),
//            Background = Brushes.White,
//            Child = new Grid
//            {
//                ColumnDefinitions =
//                {
//                    new ColumnDefinition { Width = new GridLength(3.8, GridUnitType.Star) },
//                    new ColumnDefinition { Width = new GridLength(5.2, GridUnitType.Star) }
//                }
//            }
//        };

//        var grid = (Grid)border.Child;

//        var labelBlock = new TextBlock
//        {
//            Text = label,
//            FontSize = 11,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            VerticalAlignment = VerticalAlignment.Center,
//            Margin = new Thickness(10, 0, 0, 0)
//        };

//        var valueBlock = new TextBlock
//        {
//            Text = $"{value} kg",
//            FontSize = 14,
//            FontWeight = FontWeights.Bold,
//            FontFamily = new FontFamily("Segoe UI"),
//            VerticalAlignment = VerticalAlignment.Center,
//            HorizontalAlignment = HorizontalAlignment.Right,
//            Margin = new Thickness(0, 0, 12, 0)
//        };

//        Grid.SetColumn(labelBlock, 0);
//        Grid.SetColumn(valueBlock, 1);

//        grid.Children.Add(labelBlock);
//        grid.Children.Add(valueBlock);

//        FixedPage.SetTop(border, topCm * CmToPx);
//        FixedPage.SetLeft(border, 0.55 * CmToPx);
//        page.Children.Add(border);
//    }

//    private static void AddSignatureRow(FixedPage page, double topCm)
//    {
//        AddText(page, "................", topCm, 0.75, 7.2, false);
//        AddText(page, "Operator", topCm + 0.35, 1.12, 6.8, false);

//        AddText(page, "................", topCm, 4.10, 7.2, false);
//        AddText(page, "Driver", topCm + 0.35, 4.65, 6.8, false);

//        AddText(page, "................", topCm, 7.40, 7.2, false);
//        AddText(page, "Security", topCm + 0.35, 7.85, 6.8, false);
//    }

//    private static void AddFooter(FixedPage page, TicketPrintRequest d, double topCm)
//    {
//        AddHorizontalRule(page, topCm - 0.18, 0.45, 10.1, 0.8);
//        AddCenteredText(page, "Design By R&D Department, TNM Division, Hayleys Aventura (Pvt) Ltd", topCm, 10.2, 5.8, false);
//    }

//    private static void AddText(
//        FixedPage page,
//        string text,
//        double topCm,
//        double leftCm,
//        double fontSize = 8,
//        bool bold = false)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddWrappedText(
//        FixedPage page,
//        string text,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double fontSize = 8,
//        bool bold = false,
//        double maxHeightCm = 0.6)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            MaxHeight = maxHeightCm * CmToPx,
//            TextWrapping = TextWrapping.Wrap,
//            TextTrimming = TextTrimming.CharacterEllipsis,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddCenteredText(
//        FixedPage page,
//        string text,
//        double topCm,
//        double widthCm,
//        double fontSize = 8,
//        bool bold = false)
//    {
//        var tb = new TextBlock
//        {
//            Text = text ?? string.Empty,
//            Width = widthCm * CmToPx,
//            TextAlignment = TextAlignment.Center,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            Foreground = Brushes.Black,
//            TextTrimming = TextTrimming.CharacterEllipsis
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, 0.4 * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddHorizontalRule(
//        FixedPage page,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double thicknessPx = 1.0)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }
//}









//using System;
//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    private static readonly FontFamily TicketFont = new("Bahnschrift");
//    private static readonly Brush PrimaryBrush = Brushes.Black;

//    // ── Signature column anchors ───────────────────────────────────────────────
//    private const double SigCol1Left = 1.50;
//    private const double SigCol2Left = 8.50;
//    private const double SigCol3Left = 15.50;
//    private const double SigDotsWidth = 3.80;

//    // ── Weight section anchor — shared by both split passes ───────────────────
//    // SplitFirstPass  prints 1st weight  at this row.
//    // SplitSecondPass overlays 2nd/net   at (WeightSectionTopCm + 1 row) below
//    // using the SAME coordinate system so both align on the physical paper.
//    private const double WeightSectionTopCm = 9.00;
//    private const double WeightRowStepCm = 1.15;
//    private const double WeightLabelLeftCm = 6.70;
//    private const double WeightValueLeftCm = 11.10;

//    // ─────────────────────────────────────────────────────────────────────────

//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        var page = new FixedPage
//        {
//            Width = options.WidthCm * CmToPx,
//            Height = options.HeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request);   // options offset removed — see below
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    // ── Layouts ───────────────────────────────────────────────────────────────

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d);

//        // Left column — cargo details
//        AddField(page, "Transaction No", d.TransactionNumber, 4.15, 1.35);
//        AddField(page, "Supplier", d.Supplier, 5.05, 1.35);
//        AddField(page, "Vehicle No", d.VehicleNumber, 5.95, 1.35);
//        AddField(page, "Material", d.Material, 6.85, 1.35);
//        AddField(page, "Remark", d.Remark, 7.75, 1.35);

//        // Right column — transport details
//        AddField(page, "Transporter", d.Transporter, 4.15, 12.30);
//        AddField(page, "Driver", d.Driver, 5.05, 12.30);
//        AddField(page, "Date/Time in", d.DateTimeInText, 5.95, 12.30);
//        AddField(page, "Date/Time out", "-", 6.85, 12.30);

//        // Direction label + copy tag corner
//        AddText(page, d.DirectionText, 2.95, 1.40, 11.5, true);
//        AddCopyTag(page, d.CopyTag, 2.95, 16.70);

//        // ── 1st weight ──────────────────────────────────────────────────────
//        // WeightSectionTopCm is the shared anchor. SplitSecondPass will write
//        // rows at WeightSectionTopCm+1 and WeightSectionTopCm+2 on the same paper.
//        AddWeightRow(page, "1st weight", d.FirstWeightText,
//                     WeightSectionTopCm, highlight: false);

//        // "Original" stamp — only when this copy is the original
//        AddOriginalLabel(page, d.CopyTag, WeightSectionTopCm + WeightRowStepCm);

//        AddSignatures(page);
//        AddFooter(page);
//    }

//    // SplitSecondPass: the paper from FirstPass is fed back in.
//    // We write ONLY the new data at exact absolute coordinates so it lands
//    // in the blank space left by FirstPass.
//    // The old options.SplitSecondPassTopOffsetCm / LeftOffsetCm approach caused
//    // misalignment because any non-zero offset shifts all three rows away from
//    // where FirstPass left blank space.  Use the shared constants instead.
//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d)
//    {
//        // Date/Time out — goes into the blank "- " slot left by FirstPass
//        AddField(page, "Date/Time out", d.DateTimeOutText, 6.85, 12.30);

//        // 2nd weight — one row below the 1st weight line
//        AddWeightRow(page, "2nd weight", d.SecondWeightText,
//                     WeightSectionTopCm + WeightRowStepCm, highlight: false);

//        // Net weight — two rows below
//        AddWeightRow(page, "Net weight", d.NetWeightText,
//                     WeightSectionTopCm + WeightRowStepCm * 2, highlight: true);
//    }

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d);

//        // Left column
//        AddField(page, "Transaction No", d.TransactionNumber, 4.15, 1.35);
//        AddField(page, "Supplier", d.Supplier, 5.05, 1.35);
//        AddField(page, "Vehicle No", d.VehicleNumber, 5.95, 1.35);
//        AddField(page, "Material", d.Material, 6.85, 1.35);
//        AddField(page, "Remark", d.Remark, 7.75, 1.35);

//        // Right column
//        AddField(page, "Transporter", d.Transporter, 4.15, 12.30);
//        AddField(page, "Driver", d.Driver, 5.05, 12.30);
//        AddField(page, "Date/Time in", d.DateTimeInText, 5.95, 12.30);
//        AddField(page, "Date/Time out", d.DateTimeOutText, 6.85, 12.30);

//        // Direction + copy tag
//        AddText(page, d.DirectionText, 2.95, 1.40, 11.5, true);
//        AddCopyTag(page, d.CopyTag, 2.95, 16.70);

//        // All three weights on fixed rows
//        AddWeightRow(page, "1st weight", d.FirstWeightText,
//                     WeightSectionTopCm, highlight: false);
//        AddWeightRow(page, "2nd weight", d.SecondWeightText,
//                     WeightSectionTopCm + WeightRowStepCm, highlight: false);
//        AddWeightRow(page, "Net weight", d.NetWeightText,
//                     WeightSectionTopCm + WeightRowStepCm * 2, highlight: true);

//        // "Original" stamp below net weight
//        AddOriginalLabel(page, d.CopyTag,
//                         WeightSectionTopCm + WeightRowStepCm * 3);

//        AddSignatures(page);
//        AddFooter(page);
//    }

//    // ── Header ────────────────────────────────────────────────────────────────

//    private static void AddHeader(FixedPage page, TicketPrintRequest d)
//    {
//        AddText(page, d.CompanyName, 0.70, 1.20, 22, true);
//        AddText(page, d.CompanyAddress, 1.65, 1.25, 10, false);
//        AddText(page, d.CompanyContact ?? string.Empty, 2.20, 1.25, 10, false);
//        AddHorizontalRule(page, 2.88, 1.00, 19.10, 1.5);
//    }

//    // ── Weight rows ───────────────────────────────────────────────────────────

//    private static void AddWeightRow(
//        FixedPage page,
//        string label,
//        string? value,
//        double topCm,
//        bool highlight)
//    {
//        var fontSize = highlight ? 18.0 : 16.0;
//        var brush = highlight ? Brushes.DarkRed : PrimaryBrush;

//        AddText(page, label, topCm, WeightLabelLeftCm, fontSize, true, brush);
//        AddText(page, $": {FormatWeight(value)}", topCm, WeightValueLeftCm, fontSize, true, brush);
//    }

//    // ── Original label ────────────────────────────────────────────────────────

//    private static void AddOriginalLabel(FixedPage page, string? copyTag, double topCm)
//    {
//        var normalized = NormalizeCopyTag(copyTag);
//        if (!normalized.Equals("Original", StringComparison.OrdinalIgnoreCase))
//            return;

//        // Horizontally centred over the weight block (approx midpoint 6.70–18.50 → 12.60)
//        AddText(page, "[ ORIGINAL ]", topCm, 9.80, 13, true, Brushes.DarkRed);
//    }

//    // ── Copy tag (top-right corner) ───────────────────────────────────────────

//    private static void AddCopyTag(FixedPage page, string? copyTag, double topCm, double leftCm)
//    {
//        var normalized = NormalizeCopyTag(copyTag);
//        if (string.IsNullOrWhiteSpace(normalized))
//            return;

//        AddText(page, normalized, topCm, leftCm, 11.5, true, Brushes.Black);
//    }

//    // ── Helpers ───────────────────────────────────────────────────────────────

//    private static void AddField(
//        FixedPage page,
//        string label,
//        string? value,
//        double topCm,
//        double leftCm)
//    {
//        AddText(page, $"{label.PadRight(15)}: {value ?? "-"}", topCm, leftCm, 11.5, true);
//    }

//    private static string NormalizeCopyTag(string? copyTag)
//    {
//        if (string.IsNullOrWhiteSpace(copyTag))
//            return string.Empty;

//        var value = copyTag.Trim();

//        if (value.Equals("Final", StringComparison.OrdinalIgnoreCase))
//            return string.Empty;

//        if (value.Contains("Original", StringComparison.OrdinalIgnoreCase))
//            return "Original";

//        return value;
//    }

//    private static string FormatWeight(string? value)
//    {
//        if (string.IsNullOrWhiteSpace(value))
//            return "- kg";

//        var trimmed = value.Trim();
//        return trimmed.EndsWith("kg", StringComparison.OrdinalIgnoreCase)
//            ? trimmed
//            : $"{trimmed} kg";
//    }

//    // ── Signatures ────────────────────────────────────────────────────────────

//    private static void AddSignatures(FixedPage page)
//    {
//        AddSignatureBlock(page, "Operator", SigCol1Left, 12.20);
//        AddSignatureBlock(page, "Supplier / Driver", SigCol2Left, 12.20);
//        AddSignatureBlock(page, "Security", SigCol3Left, 12.20);
//    }

//    private static void AddSignatureBlock(
//        FixedPage page,
//        string label,
//        double blockLeftCm,
//        double topCm)
//    {
//        const string dots = "......................";
//        const double dotsFontSize = 11;
//        const double labelFontSize = 9;

//        AddText(page, dots, topCm, blockLeftCm, dotsFontSize, true);

//        // Centre label under dots using approximate per-character width
//        var labelWidthCm = label.Length * 0.215;
//        var labelLeftCm = blockLeftCm + (SigDotsWidth - labelWidthCm) / 2.0;

//        AddText(page, label, topCm + 0.75, labelLeftCm, labelFontSize, false);
//    }

//    // ── Footer ────────────────────────────────────────────────────────────────

//    private static void AddFooter(FixedPage page)
//    {
//        AddText(page, "Design by: R&D Department, TNM Division, Hayleys Aventura (PVT) Ltd.",
//                13.60, 1.10, 7.8, false);
//        AddText(page, "Contact: 0117 999 777",
//                13.60, 15.20, 7.8, false);
//    }

//    // ── Primitives ────────────────────────────────────────────────────────────

//    private static void AddText(
//        FixedPage page,
//        string text,
//        double topCm,
//        double leftCm,
//        double fontSize = 10,
//        bool bold = true,
//        Brush? foreground = null)
//    {
//        var tb = new TextBlock
//        {
//            Text = text,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = TicketFont,
//            Foreground = foreground ?? PrimaryBrush
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddHorizontalRule(
//        FixedPage page,
//        double topCm,
//        double leftCm,
//        double widthCm,
//        double thicknessPx = 1.0)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }
//}


//using System.Windows;
//using System.Windows.Controls;
//using System.Windows.Documents;
//using System.Windows.Markup;
//using System.Windows.Media;
//using System.Windows.Shapes;
//using TruckMate.Application.Printing;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//internal static class TicketPrintDocumentBuilder
//{
//    private const double Dpi = 96.0;
//    private const double CmToPx = Dpi / 2.54;

//    public static FixedDocument Build(TicketPrintRequest request, PrintLayoutOptions options)
//    {
//        ArgumentNullException.ThrowIfNull(request);
//        ArgumentNullException.ThrowIfNull(options);

//        var page = new FixedPage
//        {
//            Width = options.WidthCm * CmToPx,
//            Height = options.HeightCm * CmToPx,
//            Background = Brushes.White
//        };

//        switch (request.Layout)
//        {
//            case TicketPrintLayout.SplitFirstPass:
//                ComposeSplitFirstPass(page, request);
//                break;

//            case TicketPrintLayout.SplitSecondPass:
//                ComposeSplitSecondPass(page, request, options);
//                break;

//            case TicketPrintLayout.FullFinal:
//                ComposeFullFinal(page, request);
//                break;

//            default:
//                throw new InvalidOperationException("Unsupported ticket print layout.");
//        }

//        var pageContent = new PageContent();
//        ((IAddChild)pageContent).AddChild(page);

//        var document = new FixedDocument();
//        document.Pages.Add(pageContent);

//        return document;
//    }

//    private static void AddWrappedText(
//    FixedPage page,
//    string label,
//    string value,
//    double topCm,
//    double leftCm,
//    double widthCm,
//    double fontSize = 8.5,
//    bool boldLabel = true)
//    {
//        var panel = new StackPanel
//        {
//            Orientation = Orientation.Horizontal,
//            Width = widthCm * CmToPx
//        };

//        panel.Children.Add(new TextBlock
//        {
//            Text = label,
//            Width = 2.8 * CmToPx,
//            FontSize = fontSize,
//            FontWeight = boldLabel ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI")
//        });

//        panel.Children.Add(new TextBlock
//        {
//            Text = value,
//            Width = (widthCm - 2.8) * CmToPx,
//            FontSize = fontSize,
//            FontWeight = FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI"),
//            TextWrapping = TextWrapping.Wrap
//        });

//        FixedPage.SetTop(panel, topCm * CmToPx);
//        FixedPage.SetLeft(panel, leftCm * CmToPx);
//        page.Children.Add(panel);
//    }

//    private static void ComposeSplitFirstPass(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d);

//        AddText(page, $"Transaction No : {d.TransactionNumber}", 3.9, 1.4);
//        AddText(page, $"Supplier       : {d.Supplier}", 4.7, 1.4);
//        AddText(page, $"Vehicle No     : {d.VehicleNumber}", 5.5, 1.4);
//        AddText(page, $"Material       : {d.Material}", 6.3, 1.4);
//        AddText(page, $"Remark         : {d.Remark}", 7.1, 1.4);

//        AddText(page, $"Transporter    : {d.Transporter}", 3.9, 12.4);
//        AddText(page, $"Driver         : {d.Driver}", 4.7, 12.4);
//        AddText(page, $"Date/Time in   : {d.DateTimeInText}", 5.5, 12.4);
//        AddText(page, $"Date/Time out  : -", 6.3, 12.4);

//        AddText(page, d.CopyTag, 2.8, 1.6, 10, false);
//        AddText(page, d.DirectionText, 2.8, 18.2, 10, true);

//        AddCenteredWeight(page, "1st weight", d.FirstWeightText, 8.8);

//        AddSignatures(page);
//        AddFooter(page);
//    }

//    private static void ComposeSplitSecondPass(FixedPage page, TicketPrintRequest d, PrintLayoutOptions options)
//    {
//        var top = options.SplitSecondPassTopOffsetCm;
//        var left = options.SplitSecondPassLeftOffsetCm;

//        AddText(page, $"Date/Time out : {d.DateTimeOutText}", top + 0.2, 12.4 + left);

//        AddText(page, "2nd weight", top + 1.2, 7.0 + left, 15, true);
//        AddText(page, $": {d.SecondWeightText}", top + 1.2, 11.4 + left, 15, true);

//        AddText(page, "Net weight", top + 2.2, 7.0 + left, 15, true);
//        AddText(page, $": {d.NetWeightText}", top + 2.2, 11.4 + left, 15, true);
//    }

//    private static void ComposeFullFinal(FixedPage page, TicketPrintRequest d)
//    {
//        AddHeader(page, d);

//        AddText(page, $"Transaction No : {d.TransactionNumber}", 3.9, 1.4);
//        AddText(page, $"Supplier       : {d.Supplier}", 4.7, 1.4);
//        AddText(page, $"Vehicle No     : {d.VehicleNumber}", 5.5, 1.4);
//        AddText(page, $"Material       : {d.Material}", 6.3, 1.4);
//        AddText(page, $"Remark         : {d.Remark}", 7.1, 1.4);

//        AddText(page, $"Transporter    : {d.Transporter}", 3.9, 12.4);
//        AddText(page, $"Driver         : {d.Driver}", 4.7, 12.4);
//        AddText(page, $"Date/Time in   : {d.DateTimeInText}", 5.5, 12.4);
//        AddText(page, $"Date/Time out  : {d.DateTimeOutText}", 6.3, 12.4);

//        AddText(page, d.CopyTag, 2.8, 1.6, 10, false);
//        AddText(page, d.DirectionText, 2.8, 18.2, 10, true);

//        AddCenteredWeight(page, "1st weight", d.FirstWeightText, 8.1);
//        AddCenteredWeight(page, "2nd weight", d.SecondWeightText, 9.1);
//        AddCenteredWeight(page, "Net weight", d.NetWeightText, 10.1);

//        AddSignatures(page);
//        AddFooter(page);
//    }

//    private static void AddHeader(FixedPage page, TicketPrintRequest d)
//    {
//        AddText(page, d.CompanyName, 1.1, 1.4, 16, true);
//        AddText(page, d.CompanyAddress, 1.8, 1.4, 9, false);
//        AddText(page, d.CompanyContact ?? string.Empty, 2.35, 1.4, 8, false);

//        AddHorizontalRule(page, 2.8, 1.0, 19.0);
//    }

//    private static void AddCenteredWeight(FixedPage page, string label, string value, double topCm)
//    {
//        AddText(page, label, topCm, 7.0, 15, true);
//        AddText(page, $": {value}", topCm, 11.4, 15, true);
//    }

//    private static void AddSignatures(FixedPage page)
//    {
//        AddText(page, "....................", 11.5, 1.8, 10, true);
//        AddText(page, "Operator", 12.15, 3.0, 8, false);

//        AddText(page, "....................", 11.5, 8.8, 10, true);
//        AddText(page, "Supplier / Driver", 12.15, 9.0, 8, false);

//        AddText(page, "....................", 11.5, 15.8, 10, true);
//        AddText(page, "Security", 12.15, 17.0, 8, false);
//    }

//    private static void AddFooter(FixedPage page)
//    {
//        AddText(page, "Design By RD Aventura Pvt Ltd", 13.0, 1.2, 7, false);
//        AddText(page, "Contact - 034XXXXXXX", 13.0, 16.0, 7, false);
//    }

//    private static void AddText(FixedPage page, string text, double topCm, double leftCm, double fontSize = 10, bool bold = true)
//    {
//        var tb = new TextBlock
//        {
//            Text = text,
//            FontSize = fontSize,
//            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
//            FontFamily = new FontFamily("Segoe UI")
//        };

//        FixedPage.SetTop(tb, topCm * CmToPx);
//        FixedPage.SetLeft(tb, leftCm * CmToPx);
//        page.Children.Add(tb);
//    }

//    private static void AddHorizontalRule(FixedPage page, double topCm, double leftCm, double widthCm, double thicknessPx = 1.0)
//    {
//        var line = new Rectangle
//        {
//            Width = widthCm * CmToPx,
//            Height = thicknessPx,
//            Fill = Brushes.Black,
//            SnapsToDevicePixels = true
//        };

//        FixedPage.SetTop(line, topCm * CmToPx);
//        FixedPage.SetLeft(line, leftCm * CmToPx);
//        page.Children.Add(line);
//    }
//}
