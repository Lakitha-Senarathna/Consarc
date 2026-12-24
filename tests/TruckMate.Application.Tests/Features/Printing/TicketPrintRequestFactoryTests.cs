using System.Globalization;
using System.Reflection;
using FluentAssertions;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Mappings;
using TruckMate.Application.Printing;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Tests.Features.Printing;

public sealed class TicketPrintRequestFactoryTests
{
    private static readonly DateTime SavedAt = new(2026, 7, 22, 10, 0, 0);

    private static readonly TicketPrintContext Context = new(
        "Eco Spices", "Colombo", null, null, "Supplier One", "Cinnamon", "Transporter", "operator", string.Empty);

    private static T WithId<T>(T entity, long id) where T : class
    {
        var property = entity.GetType().GetProperty("Id", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
        property.SetValue(entity, Convert.ChangeType(id, property.PropertyType));
        return entity;
    }

    private static Bag ActiveBag(int id, string code, string name, decimal grams)
    {
        return WithId(Bag.Create(code, name, grams, isActive: true), id);
    }

    /// <summary>
    /// Completed multi-bag transaction as the print/PDF workers load it: BagDetail and BagLines present.
    /// Scale 1000, Jute 100 x 100 g (10 kg), Poly 50 x 200 g (10 kg), quality 2% of 980 = 19.6, final 960.4.
    /// </summary>
    private static (WeighTransaction Transaction, Bag Jute) LoadedMultiBagTransaction()
    {
        var jute = ActiveBag(1, "JUTE", "Jute", 100m);
        var poly = ActiveBag(2, "POLY", "Poly", 200m);
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00100", "WP CA-1234", DirectionType.GR, 1, 2, null, null, null,
            14500m, false, 1, null, TicketPrintMode.Full, SavedAt, purchaseOrderNumber: "PO-1");
        WithId(transaction, 100L);
        transaction.AddBagLine(WeighTransactionBagLine.Create(100, jute, 100, true, SavedAt));
        transaction.AddBagLine(WeighTransactionBagLine.Create(100, poly, 50, false, SavedAt));
        transaction.CompleteSecondWeight(13500m, 1, null, SavedAt.AddMinutes(40));

        var detail = WeighTransactionBagDetail.CreateFromLines(
            100, 14500m, 13500m, transaction.BagLines, QualityDeductionMode.Percentage, 2m, null, SavedAt);
        typeof(WeighTransaction).GetProperty(nameof(WeighTransaction.BagDetail))!.SetValue(transaction, detail);

        return (transaction, jute);
    }

    [Fact]
    public void LoadedMultiBagTransaction_ReachesTheTicketWithBagSummaryQualityAndFinalNet()
    {
        var (transaction, _) = LoadedMultiBagTransaction();

        var request = TicketPrintRequestFactory.Create(transaction.ToDto(), TicketPrintLayout.FullFinal, Context);

        request.BagSummaryText.Should().Be("Jute x100, Poly x50");
        request.BagCountText.Should().Be("150");
        request.ScaleNetWeightText.Should().Be("1,000");
        request.BagDeductionText.Should().Be("20.000");
        request.NetAfterBagsText.Should().Be("980.000");
        request.QualityDeductionText.Should().Be("19.600");
        request.FinalNetWeightText.Should().Be("960.400");
    }

    [Fact]
    public void Reprint_UsesSnapshottedBagValues_NotTheCurrentBagMaster()
    {
        var (transaction, jute) = LoadedMultiBagTransaction();

        // The Bag master is edited after the transaction was completed.
        jute.Update("JUTE-NEW", "Renamed Jute", 999m);

        var request = TicketPrintRequestFactory.Create(transaction.ToDto(), TicketPrintLayout.FullFinal, Context);

        request.BagSummaryText.Should().Be("Jute x100, Poly x50");
        request.BagDeductionText.Should().Be("20.000");
        request.FinalNetWeightText.Should().Be("960.400");
    }

    [Fact]
    public void LegacyCompletedTransactionWithoutBagDetail_ShowsNoQualityOrAfterBagsLines()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00101", "WP CA-1234", DirectionType.GR, 1, 2, null, null, null,
            14500m, false, 1, null, TicketPrintMode.Full, SavedAt);
        transaction.CompleteSecondWeight(4200m, 1, null, SavedAt.AddMinutes(30));

        var request = TicketPrintRequestFactory.Create(transaction.ToDto(), TicketPrintLayout.FullFinal, Context);

        request.BagSummaryText.Should().BeEmpty();
        request.QualityDeductionText.Should().BeEmpty();
        request.NetAfterBagsText.Should().BeEmpty();
        request.FinalNetWeightText.Should().Be("10,300.000");
    }

    [Fact]
    public void BagOnlyDeduction_ShowsAfterBagsButNoQualityLine()
    {
        var dto = new WeighTransactionDto
        {
            TransactionNumber = "26-00102",
            SecondWeight = 13500m,
            ScaleNetWeightKg = 1000m,
            BagDeductionKg = 20m,
            NetAfterBagDeductionKg = 980m,
            QualityDeductionMode = QualityDeductionMode.None,
            QualityDeductionKg = 0m,
            FinalNetWeightKg = 980m
        };

        var request = TicketPrintRequestFactory.Create(dto, TicketPrintLayout.FullFinal, Context);

        request.QualityDeductionText.Should().BeEmpty();
        request.NetAfterBagsText.Should().Be("980.000");
        request.FinalNetWeightText.Should().Be("980.000");
    }

    [Fact]
    public void Formatting_IgnoresTheCurrentCulture()
    {
        var (transaction, _) = LoadedMultiBagTransaction();
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            var request = TicketPrintRequestFactory.Create(transaction.ToDto(), TicketPrintLayout.FullFinal, Context);

            request.ScaleNetWeightText.Should().Be("1,000");
            request.FinalNetWeightText.Should().Be("960.400");
            request.DateTimeInText.Should().Be("22/07/2026 10:00");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void CalculationExample_MatchesTheDomainCalculator()
    {
        var result = WeighingDeductionCalculator.Calculate(
            1000m, new[] { 10m, 10m }, QualityDeductionMode.Percentage, 2m, null);

        result.FinalNetKilograms.Should().Be(960.4m);
    }
}
