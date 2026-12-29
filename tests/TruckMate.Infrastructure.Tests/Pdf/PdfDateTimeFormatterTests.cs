using System.Globalization;
using FluentAssertions;
using TruckMate.Infrastructure.Pdf;

namespace TruckMate.Infrastructure.Tests.Pdf;

public sealed class PdfDateTimeFormatterTests
{
    // Operator saved the weighing at 10:00 (local wall-clock). The database column is named *Utc but holds
    // that local value, and EF materialises it with DateTimeKind.Unspecified.
    private static readonly DateTime SavedAtTen = new(2026, 7, 22, 10, 0, 0);

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Utc)]
    public void FormatDateTime_PrintsTheStoredWallClockTimeForEveryDateTimeKind(DateTimeKind kind)
    {
        var stored = DateTime.SpecifyKind(SavedAtTen, kind);

        PdfDateTimeFormatter.FormatDateTime(stored).Should().Be("22-07-2026 10:00");
    }

    [Fact]
    public void FormatDateTime_IsNotShiftedByTheSriLankaOffset_UnlikeTheOldToLocalTimeBehaviour()
    {
        // Reproduces the defect without depending on the machine time zone: treating the Unspecified value as UTC
        // and converting to Sri Lanka time (+05:30) is exactly what ToLocalTime() did on a Sri Lanka PC.
        TimeZoneInfo sriLanka;
        try
        {
            sriLanka = TimeZoneInfo.FindSystemTimeZoneById("Sri Lanka Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return; // Time-zone database without this id; the Theory above still pins the contract.
        }

        var oldBehaviour = TimeZoneInfo.ConvertTimeFromUtc(SavedAtTen, sriLanka).ToString("dd-MM-yyyy HH:mm");
        oldBehaviour.Should().Be("22-07-2026 15:30");

        PdfDateTimeFormatter.FormatDateTime(SavedAtTen).Should().NotBe(oldBehaviour);
    }

    [Fact]
    public void FormatDateTime_CloseToMidnight_DoesNotRollToTheNextDay()
    {
        var lateEvening = new DateTime(2026, 7, 22, 21, 15, 0);

        PdfDateTimeFormatter.FormatDateTime(lateEvening).Should().Be("22-07-2026 21:15");
        PdfDateTimeFormatter.FormatDate(lateEvening).Should().Be("22-07-2026");
    }

    [Fact]
    public void Formatters_AreCultureIndependentAndHandleMissingValues()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");

            PdfDateTimeFormatter.FormatDateTime(SavedAtTen).Should().Be("22-07-2026 10:00");
            PdfDateTimeFormatter.FormatTicketDateTime(SavedAtTen).Should().Be("22/07/2026 10:00");
            PdfDateTimeFormatter.FormatDateTime((DateTime?)null).Should().Be("-");
            PdfDateTimeFormatter.FormatTicketDateTime((DateTime?)null).Should().Be("-");
            PdfDateTimeFormatter.FormatDate(null).Should().Be("-");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
