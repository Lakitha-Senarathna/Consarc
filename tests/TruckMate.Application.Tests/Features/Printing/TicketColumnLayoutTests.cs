using FluentAssertions;
using TruckMate.Application.Printing;

namespace TruckMate.Application.Tests.Features.Printing;

public sealed class TicketColumnLayoutTests
{
    private const string LongSupplier = "CEYLON ECO SPICES INTERNATIONAL EXPORTS PRIVATE LIMITED";
    private const string LongMaterial = "PREMIUM CEYLON CINNAMON WHOLE STICKS EXPORT QUALITY";
    private const string LongPurchaseOrder = "PO-ECO-SPICES-2026-000000000123";

    private const string MultiBagSummary = "JUTE X100, POLY X50, HESSIAN X25, PAPER X10";

    private const string ManyBagSummary =
        "JUTE 50KG X100, POLY 25KG X50, HESSIAN 40KG X25, PAPER 10KG X10, " +
        "WOVEN 50KG X75, LINED JUTE X12, MESH 20KG X30, CARTON X5";

    private const double Tolerance = 0.0001;

    private static double LeftWidth => TicketColumnLayout.MaxValueWidthCm(TicketColumn.Left, TicketColumnLayout.LeftValueLeftCm);

    private static double RightWidth => TicketColumnLayout.MaxValueWidthCm(TicketColumn.Right, TicketColumnLayout.RightValueLeftCm);

    // ---------------------------------------------------------------- column bounds

    [Theory]
    [InlineData(5.50)]
    [InlineData(6.00)]
    [InlineData(1.30)]
    public void LeftColumnMaxWidth_NeverReachesTheRightColumnLeftEdge(double leftCm)
    {
        var width = TicketColumnLayout.MaxValueWidthCm(TicketColumn.Left, leftCm);

        (leftCm + width).Should().BeLessThan(TicketColumnLayout.RightLabelLeftCm);
        (leftCm + width).Should().BeLessThanOrEqualTo(TicketColumnLayout.RightLabelLeftCm - TicketColumnLayout.ColumnGapCm + Tolerance);
    }

    [Fact]
    public void LeftValueColumn_IsAboutSixCentimetresWide()
    {
        LeftWidth.Should().BeApproximately(6.0, Tolerance);
    }

    [Fact]
    public void RightColumnMaxWidth_StopsAtThePageMargin()
    {
        var right = TicketColumnLayout.RightValueLeftCm + RightWidth;

        right.Should().BeApproximately(TicketColumnLayout.PageWidthCm - TicketColumnLayout.PageRightMarginCm, Tolerance);
        right.Should().BeLessThan(TicketColumnLayout.PageWidthCm);
        RightWidth.Should().BeApproximately(4.8, Tolerance);
    }

    [Fact]
    public void ColumnValuePositions_AreOrderedAndDoNotOverlapRightLabels()
    {
        TicketColumnLayout.LeftValueLeftCm.Should().BeLessThan(TicketColumnLayout.RightLabelLeftCm);
        TicketColumnLayout.RightLabelLeftCm.Should().BeLessThan(TicketColumnLayout.RightColonLeftCm);
        TicketColumnLayout.RightColonLeftCm.Should().BeLessThan(TicketColumnLayout.RightValueLeftCm);
    }

    // ---------------------------------------------------------------- estimator

    [Fact]
    public void TextWidthEstimate_GrowsWithFontSizeAndLength()
    {
        var small = TicketColumnLayout.EstimateTextWidthCm("SUPPLIER", 10);
        var large = TicketColumnLayout.EstimateTextWidthCm("SUPPLIER", 20);
        var longer = TicketColumnLayout.EstimateTextWidthCm("SUPPLIER ONE", 10);

        large.Should().BeApproximately(small * 2, Tolerance);
        longer.Should().BeGreaterThan(small);
        TicketColumnLayout.EstimateTextWidthCm(string.Empty, 14).Should().Be(0);
    }

    [Fact]
    public void GlyphEstimate_IsNotNarrowerThanTheAverageForWideCapitals()
    {
        TicketColumnLayout.EstimateGlyphWidthEm('W').Should().BeGreaterThan(TicketColumnLayout.AverageGlyphWidthEm);
        TicketColumnLayout.EstimateGlyphWidthEm('I').Should().BeLessThan(TicketColumnLayout.AverageGlyphWidthEm);
    }

    [Fact]
    public void LineCount_BreaksAfterSpacesAndHyphensAndSplitsLongWords()
    {
        TicketColumnLayout.EstimateLineCount("ECO", 14, 6.0).Should().Be(1);
        TicketColumnLayout.EstimateLineCount(LongSupplier, 14, 6.0).Should().BeGreaterThan(1);
        TicketColumnLayout.EstimateLineCount(new string('M', 60), 14, 6.0).Should().BeGreaterThan(2);
    }

    // ---------------------------------------------------------------- short values unchanged

    [Theory]
    [InlineData("ECO SPICES")]
    [InlineData("CINNAMON")]
    [InlineData("PO-1")]
    [InlineData("WP CA-1234")]
    [InlineData("26-00100")]
    public void ShortValues_StayOnOneLineAtTheNormalFont(string text)
    {
        var fit = TicketColumnLayout.Fit(text, 14, LeftWidth, maxLines: 2, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        fit.DisplayText.Should().Be(text);
        fit.Lines.Should().Be(1);
        fit.FontSize.Should().Be(14);
        fit.IsTrimmed.Should().BeFalse();
    }

    [Fact]
    public void EmptyValue_IsReturnedUnchanged()
    {
        var fit = TicketColumnLayout.Fit(null, 14, LeftWidth);

        fit.DisplayText.Should().BeEmpty();
        fit.Lines.Should().Be(1);
        fit.FontSize.Should().Be(14);
        fit.IsTrimmed.Should().BeFalse();
    }

    // ---------------------------------------------------------------- long values

    [Theory]
    [InlineData(LongSupplier)]
    [InlineData(LongMaterial)]
    public void LongSupplierAndMaterial_WrapInsideTheLeftColumnAndTheRowSlot(string text)
    {
        var fit = TicketColumnLayout.Fit(
            text, 14, LeftWidth, maxLines: 2, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        fit.IsTrimmed.Should().BeFalse();
        fit.DisplayText.Should().Be(text);
        fit.Lines.Should().Be(2);
        fit.FontSize.Should().BeApproximately(TicketColumnLayout.DefaultMinFontSize, Tolerance);
        fit.BlockHeightCm.Should().BeLessThanOrEqualTo(TicketColumnLayout.RowSlotHeightCm);
        TicketColumnLayout.EstimateLineCount(fit.DisplayText, fit.FontSize, LeftWidth).Should().BeLessThanOrEqualTo(fit.Lines);
    }

    [Fact]
    public void LongPurchaseOrder_StepsTheFontDownOnOneLineInsideTheLeftColumn()
    {
        var fit = TicketColumnLayout.Fit(
            LongPurchaseOrder, 14, LeftWidth, maxLines: 2, maxHeightCm: TicketColumnLayout.PurchaseOrderSlotHeightCm);

        fit.IsTrimmed.Should().BeFalse();
        fit.DisplayText.Should().Be(LongPurchaseOrder);
        fit.Lines.Should().Be(1);
        fit.FontSize.Should().BeLessThan(14);
        fit.FontSize.Should().BeGreaterThanOrEqualTo(TicketColumnLayout.DefaultMinFontSize);
        TicketColumnLayout.EstimateTextWidthCm(fit.DisplayText, fit.FontSize).Should().BeLessThanOrEqualTo(LeftWidth);
        (TicketColumnLayout.LeftValueLeftCm + LeftWidth).Should().BeLessThan(TicketColumnLayout.RightLabelLeftCm);
    }

    [Fact]
    public void LongValueInAOneLineSlot_IsNeverWrappedWhenOnlyOneLineIsAllowed()
    {
        var fit = TicketColumnLayout.Fit(LongSupplier, 14, LeftWidth, maxLines: 1);

        fit.Lines.Should().Be(1);
        fit.IsTrimmed.Should().BeTrue();
        fit.DisplayText.Should().EndWith("…");
        fit.FontSize.Should().BeApproximately(TicketColumnLayout.DefaultMinFontSize, Tolerance);
        TicketColumnLayout.EstimateTextWidthCm(fit.DisplayText, fit.FontSize).Should().BeLessThanOrEqualTo(LeftWidth);
    }

    [Fact]
    public void ExtremelyLongValue_IsTrimmedWithAnEllipsisInsideTheBoundedBlock()
    {
        var text = string.Join(" ", LongSupplier, LongSupplier, LongSupplier);

        var fit = TicketColumnLayout.Fit(
            text, 14, LeftWidth, maxLines: 2, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        fit.IsTrimmed.Should().BeTrue();
        fit.DisplayText.Should().EndWith("…");
        fit.DisplayText.Length.Should().BeLessThan(text.Length);
        fit.Lines.Should().BeLessThanOrEqualTo(2);
        fit.BlockHeightCm.Should().BeLessThanOrEqualTo(TicketColumnLayout.RowSlotHeightCm);
        TicketColumnLayout.EstimateLineCount(fit.DisplayText, fit.FontSize, LeftWidth).Should().BeLessThanOrEqualTo(2);
    }

    [Theory]
    [InlineData(LongSupplier)]
    [InlineData(LongMaterial)]
    [InlineData(LongPurchaseOrder)]
    [InlineData("TRANSPORTER ONE LOGISTICS AND FREIGHT FORWARDING SERVICES PRIVATE LIMITED COLOMBO")]
    public void RightColumnValues_StayInsideThePageMargin(string text)
    {
        var fit = TicketColumnLayout.Fit(
            text, 14, RightWidth, maxLines: 2, maxHeightCm: TicketColumnLayout.RowSlotHeightCm);

        fit.BlockHeightCm.Should().BeLessThanOrEqualTo(TicketColumnLayout.RowSlotHeightCm);
        fit.Lines.Should().BeLessThanOrEqualTo(2);
        TicketColumnLayout.EstimateLineCount(fit.DisplayText, fit.FontSize, RightWidth).Should().BeLessThanOrEqualTo(fit.Lines);
        (TicketColumnLayout.RightValueLeftCm + RightWidth).Should().BeLessThanOrEqualTo(TicketColumnLayout.PageWidthCm - TicketColumnLayout.PageRightMarginCm + Tolerance);
    }

    // ---------------------------------------------------------------- bag summary and weights

    [Theory]
    [InlineData(MultiBagSummary)]
    [InlineData(ManyBagSummary)]
    public void BagSummary_StaysOnOneLineInsideTheLowerBlock(string text)
    {
        var fit = TicketColumnLayout.Fit(
            text, 10, TicketColumnLayout.LowerBlockWidthCm, maxLines: 1, minFontSize: TicketColumnLayout.DefaultMinFontSize);

        fit.Lines.Should().Be(1);
        fit.FontSize.Should().BeLessThanOrEqualTo(10);
        fit.FontSize.Should().BeGreaterThanOrEqualTo(TicketColumnLayout.DefaultMinFontSize);
        TicketColumnLayout.EstimateTextWidthCm(fit.DisplayText, fit.FontSize).Should().BeLessThanOrEqualTo(TicketColumnLayout.LowerBlockWidthCm);
        (TicketColumnLayout.LeftValueLeftCm + TicketColumnLayout.LowerBlockWidthCm).Should().BeLessThan(TicketColumnLayout.PageWidthCm - TicketColumnLayout.PageRightMarginCm);
    }

    [Fact]
    public void TypicalMultiBagSummary_IsUnchanged()
    {
        var fit = TicketColumnLayout.Fit(MultiBagSummary, 10, TicketColumnLayout.LowerBlockWidthCm, maxLines: 1);

        fit.DisplayText.Should().Be(MultiBagSummary);
        fit.FontSize.Should().Be(10);
        fit.IsTrimmed.Should().BeFalse();
    }

    [Theory]
    [InlineData("12,345 kg")]
    [InlineData("123,456 kg")]
    public void LeftColumnWeights_FitOnOneLineAtSixteen(string text)
    {
        var fit = TicketColumnLayout.Fit(text, TicketColumnLayout.LargestOtherValueFontSize, LeftWidth, maxLines: 1);

        fit.DisplayText.Should().Be(text);
        fit.Lines.Should().Be(1);
        fit.FontSize.Should().Be(TicketColumnLayout.LargestOtherValueFontSize);
        fit.IsTrimmed.Should().BeFalse();
    }

    [Theory]
    [InlineData("12,345.678 kg")]
    [InlineData("123,456.789 kg")]
    public void RightColumnDeductionWeights_FitOnOneLineAtFourteen(string text)
    {
        var fit = TicketColumnLayout.Fit(text, 14, RightWidth, maxLines: 1);

        fit.DisplayText.Should().Be(text);
        fit.Lines.Should().Be(1);
        fit.FontSize.Should().Be(14);
        fit.IsTrimmed.Should().BeFalse();
    }

    // ---------------------------------------------------------------- final net prominence

    [Theory]
    [InlineData("12,345.678 kg")]
    [InlineData("123,456.789 kg")]
    public void FinalNet_StaysTwentyOnOneLineForFiveAndSixDigitWeights(string text)
    {
        var fit = TicketColumnLayout.Fit(
            text,
            TicketColumnLayout.FinalNetFontSize,
            RightWidth,
            maxLines: 1,
            minFontSize: TicketColumnLayout.FinalNetMinFontSize);

        fit.DisplayText.Should().Be(text);
        fit.Lines.Should().Be(1);
        fit.FontSize.Should().Be(TicketColumnLayout.FinalNetFontSize);
        fit.IsTrimmed.Should().BeFalse();
        TicketColumnLayout.EstimateTextWidthCm(fit.DisplayText, fit.FontSize).Should().BeLessThanOrEqualTo(RightWidth);
    }

    [Fact]
    public void FinalNet_IsNeverSmallerThanTheLargestFontUsedForOtherValues()
    {
        var others = new[]
        {
            TicketColumnLayout.Fit("123,456 kg", 16, LeftWidth, maxLines: 1).FontSize,
            TicketColumnLayout.Fit("12,345 kg", 16, LeftWidth, maxLines: 1).FontSize,
            TicketColumnLayout.Fit(LongSupplier, 14, LeftWidth, 2, TicketColumnLayout.RowSlotHeightCm).FontSize,
            TicketColumnLayout.Fit(LongMaterial, 14, LeftWidth, 2, TicketColumnLayout.RowSlotHeightCm).FontSize,
            TicketColumnLayout.Fit(LongPurchaseOrder, 14, LeftWidth, 2, TicketColumnLayout.PurchaseOrderSlotHeightCm).FontSize,
            TicketColumnLayout.Fit("123,456.789 kg", 14, RightWidth, maxLines: 1).FontSize,
            TicketColumnLayout.Fit("01/01/2026 10:00", 12, RightWidth, maxLines: 1).FontSize,
            TicketColumnLayout.Fit(MultiBagSummary, 10, TicketColumnLayout.LowerBlockWidthCm, maxLines: 1).FontSize
        };

        var finalNet = TicketColumnLayout.Fit(
            "123,456.789 kg",
            TicketColumnLayout.FinalNetFontSize,
            RightWidth,
            maxLines: 1,
            minFontSize: TicketColumnLayout.FinalNetMinFontSize);

        finalNet.FontSize.Should().BeGreaterThanOrEqualTo(others.Max());
        TicketColumnLayout.FinalNetFontSize.Should().BeGreaterThan(TicketColumnLayout.LargestOtherValueFontSize);
        TicketColumnLayout.FinalNetMinFontSize.Should().BeGreaterThanOrEqualTo(TicketColumnLayout.LargestOtherValueFontSize);
    }

    [Fact]
    public void FinalNet_EvenWhenAbsurdlyLong_NeverDropsBelowTheOtherValueFont()
    {
        var fit = TicketColumnLayout.Fit(
            "1,234,567,890,123.789 kg",
            TicketColumnLayout.FinalNetFontSize,
            RightWidth,
            maxLines: 1,
            minFontSize: TicketColumnLayout.FinalNetMinFontSize);

        fit.FontSize.Should().BeGreaterThanOrEqualTo(TicketColumnLayout.LargestOtherValueFontSize);
        fit.Lines.Should().Be(1);
    }

    [Fact]
    public void Fit_RejectsInvalidArguments()
    {
        var zeroWidth = () => TicketColumnLayout.Fit("A", 14, 0);
        var zeroLines = () => TicketColumnLayout.Fit("A", 14, 5, maxLines: 0);

        zeroWidth.Should().Throw<ArgumentOutOfRangeException>();
        zeroLines.Should().Throw<ArgumentOutOfRangeException>();
    }
}
