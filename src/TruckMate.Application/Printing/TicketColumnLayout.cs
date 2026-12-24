namespace TruckMate.Application.Printing;

/// <summary>Logical value column of the weighbridge ticket.</summary>
public enum TicketColumn
{
    /// <summary>Values that start at <see cref="TicketColumnLayout.LeftValueLeftCm"/> (supplier, material, weights...).</summary>
    Left,

    /// <summary>Values that start at <see cref="TicketColumnLayout.RightValueLeftCm"/> (dates, bag counts, final net...).</summary>
    Right
}

/// <summary>Outcome of fitting one value into a bounded column slot.</summary>
/// <param name="DisplayText">Text to draw. Equals the input unless <see cref="IsTrimmed"/> is true.</param>
/// <param name="FontSize">WPF font size (device independent units, 1/96 inch) to draw with.</param>
/// <param name="Lines">Number of lines the text is expected to occupy (1 means no wrapping).</param>
/// <param name="IsTrimmed">True when the text did not fit and was cut with an ellipsis as a last resort.</param>
/// <param name="BlockHeightCm">Estimated height of the text block in cm (line height * lines).</param>
public sealed record TicketTextFit(
    string DisplayText,
    double FontSize,
    int Lines,
    bool IsTrimmed,
    double BlockHeightCm);

/// <summary>
/// Pure (no WPF) layout rules for the ticket value columns. TicketPrintDocumentBuilder calls this so a long
/// supplier / material / PO number cannot run into the right-hand column of the 21.6 x 14 cm ticket.
/// Font sizes are WPF font sizes, i.e. device independent pixels (1/96 inch), exactly what the builder assigns.
/// The glyph widths are a conservative estimate for Segoe UI SemiBold (they over-estimate on purpose), so a
/// value that the estimator accepts is also expected to fit when WPF renders it. Physical print appearance
/// still needs manual QA.
/// </summary>
public static class TicketColumnLayout
{
    // Page geometry (cm). Matches TicketPrintDocumentBuilder.
    public const double PageWidthCm = 21.6;
    public const double PageRightMarginCm = 0.40;

    // Column positions (cm). Left column: label / colon / value. Right column: label / colon / value.
    public const double LeftLabelLeftCm = 1.30;
    public const double LeftColonLeftCm = 5.00;
    public const double LeftValueLeftCm = 5.50;
    public const double RightLabelLeftCm = 11.80;
    public const double RightColonLeftCm = 16.00;
    public const double RightValueLeftCm = 16.40;

    /// <summary>Empty space kept between a left-column value and the right-column labels.</summary>
    public const double ColumnGapCm = 0.30;

    /// <summary>Existing width of the full-width lower blocks (bag summary, remarks) starting at the left value position.</summary>
    public const double LowerBlockWidthCm = 13.90;

    // Vertical slots (cm).
    /// <summary>Rows of the details block are 0.50 cm apart.</summary>
    public const double RowSlotHeightCm = 0.50;

    /// <summary>The PO number row (5.45) is followed by a gap until the 1st weight row (6.35).</summary>
    public const double PurchaseOrderSlotHeightCm = 0.85;

    // Font sizes (WPF units).
    public const double DefaultMinFontSize = 8.0;
    public const double FontStep = 0.5;

    /// <summary>Largest font used for any value other than Final Net (1st / 2nd weight and scale net).</summary>
    public const double LargestOtherValueFontSize = 16.0;

    public const double FinalNetFontSize = 20.0;

    /// <summary>Final Net may step down for very long numbers but never below the largest other value font.</summary>
    public const double FinalNetMinFontSize = LargestOtherValueFontSize;

    /// <summary>Line height used for wrapped blocks, as a factor of the font size (the builder applies the same factor).</summary>
    public const double LineHeightFactor = 1.15;

    /// <summary>Average glyph width in em for mixed ticket text (Segoe UI SemiBold, rounded up).</summary>
    public const double AverageGlyphWidthEm = 0.62;

    private const double SafetyFactor = 1.04;
    private const double PxToCm = 2.54 / 96.0;
    private const char Ellipsis = '…';

    /// <summary>
    /// Maximum width in cm of a value whose left edge is <paramref name="leftCm"/>.
    /// Left column values stop <see cref="ColumnGapCm"/> before the right-column labels;
    /// right column values stop at the page margin.
    /// </summary>
    public static double MaxValueWidthCm(TicketColumn column, double leftCm)
    {
        var limit = column == TicketColumn.Left
            ? RightLabelLeftCm - ColumnGapCm
            : PageWidthCm - PageRightMarginCm;

        return Math.Max(0.5, limit - leftCm);
    }

    /// <summary>Estimated glyph width in em (conservative, includes a small safety factor).</summary>
    public static double EstimateGlyphWidthEm(char c)
    {
        double em;

        if (c > 'ɏ')
        {
            em = 1.00; // non-Latin scripts: assume a full em
        }
        else if (c == Ellipsis)
        {
            em = 1.00;
        }
        else if (c == ' ')
        {
            em = 0.30;
        }
        else if (c >= '0' && c <= '9')
        {
            em = 0.58;
        }
        else if (c == 'W')
        {
            em = 0.98;
        }
        else if (c == 'M' || c == 'm')
        {
            em = 0.92;
        }
        else if (c == 'w')
        {
            em = 0.82;
        }
        else if (c == '@' || c == '%')
        {
            em = 1.00;
        }
        else if (c == '&')
        {
            em = 0.78;
        }
        else if (c == 'I')
        {
            em = 0.32;
        }
        else if (c == 'i' || c == 'l' || c == 'j' || c == '.' || c == ',' || c == ':' || c == ';' || c == '!' || c == '|' || c == '\'')
        {
            em = 0.30;
        }
        else if (c == '-')
        {
            em = 0.40;
        }
        else if (c == '/' || c == '(' || c == ')')
        {
            em = 0.45;
        }
        else if (c >= 'A' && c <= 'Z')
        {
            em = 0.70;
        }
        else if (c >= 'a' && c <= 'z')
        {
            em = 0.58;
        }
        else
        {
            em = 0.70;
        }

        return em * SafetyFactor;
    }

    /// <summary>Estimated width in em of the whole string on a single line.</summary>
    public static double EstimateTextWidthEm(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        var total = 0.0;
        foreach (var c in text)
            total += EstimateGlyphWidthEm(c);

        return total;
    }

    /// <summary>Estimated width in cm of the whole string on a single line at the given font size.</summary>
    public static double EstimateTextWidthCm(string? text, double fontSize)
    {
        return EstimateTextWidthEm(text) * fontSize * PxToCm;
    }

    /// <summary>Height in cm of a block of <paramref name="lines"/> lines at the given font size.</summary>
    public static double BlockHeightCm(int lines, double fontSize)
    {
        return Math.Max(1, lines) * fontSize * LineHeightFactor * PxToCm;
    }

    /// <summary>
    /// Estimated number of lines needed when the text wraps inside <paramref name="widthCm"/>.
    /// Breaks are allowed after spaces and hyphens; a chunk wider than the line is broken by character.
    /// The result is an upper-biased estimate (never fewer lines than WPF is expected to use).
    /// </summary>
    public static int EstimateLineCount(string? text, double fontSize, double widthCm)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 1;

        var emCm = fontSize * PxToCm;
        var limitEm = widthCm / emCm;

        var lines = 1;
        var lineEm = 0.0;
        var chunkEm = 0.0;
        var spaceEm = 0.0;
        var inTrailingSpaces = false;

        void FlushChunk()
        {
            if (chunkEm <= 0)
            {
                lineEm += spaceEm;
                chunkEm = 0;
                spaceEm = 0;
                inTrailingSpaces = false;
                return;
            }

            if (lineEm > 0 && lineEm + chunkEm > limitEm)
            {
                lines++;
                lineEm = 0;
            }

            if (chunkEm > limitEm)
            {
                var extra = (int)Math.Ceiling(chunkEm / limitEm) - 1;
                lines += extra;
                lineEm = limitEm; // conservative: the next chunk starts a new line
            }
            else
            {
                lineEm += chunkEm;
            }

            lineEm += spaceEm;
            chunkEm = 0;
            spaceEm = 0;
            inTrailingSpaces = false;
        }

        foreach (var c in text.Trim())
        {
            var w = EstimateGlyphWidthEm(c);

            if (c == ' ')
            {
                spaceEm += w;
                inTrailingSpaces = true;
                continue;
            }

            if (inTrailingSpaces)
                FlushChunk();

            chunkEm += w;

            if (c == '-')
                FlushChunk();
        }

        FlushChunk();
        return lines;
    }

    /// <summary>
    /// Chooses how to draw <paramref name="text"/> in a slot <paramref name="widthCm"/> wide.
    /// Order of preference: (1) one line, stepping the font down from <paramref name="fontSize"/> to
    /// <paramref name="minFontSize"/>; (2) if <paramref name="maxLines"/> allows, wrapped onto several lines at the
    /// largest font whose block still fits <paramref name="maxHeightCm"/>; (3) as a last resort the text is cut
    /// with an ellipsis at the minimum font so that it still fits. Short values are returned unchanged
    /// (one line, requested font size).
    /// </summary>
    public static TicketTextFit Fit(
        string? text,
        double fontSize,
        double widthCm,
        int maxLines = 1,
        double maxHeightCm = double.PositiveInfinity,
        double minFontSize = DefaultMinFontSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(fontSize, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(widthCm, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLines, 1);

        var value = (text ?? string.Empty).Trim();
        var minFont = Math.Min(minFontSize, fontSize);

        if (value.Length == 0)
            return new TicketTextFit(string.Empty, fontSize, 1, false, BlockHeightCm(1, fontSize));

        // Phase 1: single line, largest font first.
        for (var i = 0; ; i++)
        {
            var fs = fontSize - (i * FontStep);
            if (fs < minFont - 1e-9)
                break;

            var height = BlockHeightCm(1, fs);
            if (height > maxHeightCm + 1e-9)
                continue;

            if (EstimateTextWidthCm(value, fs) <= widthCm)
                return new TicketTextFit(value, fs, 1, false, height);
        }

        // Phase 2: wrapped, largest font whose block fits the slot.
        if (maxLines > 1)
        {
            for (var i = 0; ; i++)
            {
                var fs = fontSize - (i * FontStep);
                if (fs < minFont - 1e-9)
                    break;

                var lines = EstimateLineCount(value, fs, widthCm);
                if (lines > maxLines)
                    continue;

                var height = BlockHeightCm(lines, fs);
                if (height > maxHeightCm + 1e-9)
                    continue;

                return new TicketTextFit(value, fs, lines, false, height);
            }
        }

        // Phase 3: trim with an ellipsis at the minimum font.
        var allowedLines = 1;
        for (var l = 2; l <= maxLines; l++)
        {
            if (BlockHeightCm(l, minFont) <= maxHeightCm + 1e-9)
                allowedLines = l;
        }

        var trimmed = TrimToLines(value, minFont, widthCm, allowedLines);
        var trimmedLines = Math.Min(allowedLines, EstimateLineCount(trimmed, minFont, widthCm));
        return new TicketTextFit(trimmed, minFont, trimmedLines, true, BlockHeightCm(trimmedLines, minFont));
    }

    private static string TrimToLines(string value, double fontSize, double widthCm, int allowedLines)
    {
        for (var length = value.Length - 1; length >= 1; length--)
        {
            var candidate = value.Substring(0, length).TrimEnd() + Ellipsis;

            var fits = allowedLines == 1
                ? EstimateTextWidthCm(candidate, fontSize) <= widthCm
                : EstimateLineCount(candidate, fontSize, widthCm) <= allowedLines;

            if (fits)
                return candidate;
        }

        return Ellipsis.ToString();
    }
}
