using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Domain.Tests.Entities;

public sealed class MultiBagAndQualityDeductionTests
{
    [Fact]
    public void ThreeBagTypes_AndPercentageQuality_UsePostBagNet()
    {
        var lines = new[]
        {
            WeighTransactionBagLine.Create(10, Bag(1, "JUTE", 100m), 100, true),
            WeighTransactionBagLine.Create(10, Bag(2, "POLY", 200m), 50, false),
            WeighTransactionBagLine.Create(10, Bag(3, "SMALL", 50m), 25, false)
        };

        var detail = WeighTransactionBagDetail.CreateFromLines(
            10, 1000m, 0m, lines, QualityDeductionMode.Percentage, 2m, null);

        detail.BagCount.Should().Be(175);
        detail.BagDeductionKilograms.Should().Be(21.25m);
        detail.NetAfterBagDeductionKilograms.Should().Be(978.75m);
        detail.QualityDeductionKilograms.Should().Be(19.575m);
        detail.FinalNetWeightKilograms.Should().Be(959.175m);
        lines[0].BagUnitWeightGrams.Should().Be(100m);
    }

    [Fact]
    public void PercentageExample_ProducesExpectedFinalNet()
    {
        var result = WeighingDeductionCalculator.Calculate(
            1000m, new[] { 10m, 10m }, QualityDeductionMode.Percentage, 2m, null);

        result.NetAfterBagDeductionKilograms.Should().Be(980m);
        result.QualityDeductionKilograms.Should().Be(19.6m);
        result.FinalNetKilograms.Should().Be(960.4m);
    }

    [Fact]
    public void QuantityAndNone_AreOptionalAndCalculatedCorrectly()
    {
        WeighingDeductionCalculator.Calculate(1000m, new[] { 20m },
            QualityDeductionMode.QuantityKilograms, null, 20m).FinalNetKilograms.Should().Be(960m);
        WeighingDeductionCalculator.Calculate(1000m, new[] { 20m },
            QualityDeductionMode.None, null, null).FinalNetKilograms.Should().Be(980m);
    }

    [Fact]
    public void InvalidDeductions_RejectInsteadOfClamping()
    {
        Action excessiveBags = () => WeighingDeductionCalculator.Calculate(10m, new[] { 11m },
            QualityDeductionMode.None, null, null);
        Action excessiveQuality = () => WeighingDeductionCalculator.Calculate(10m, new[] { 1m },
            QualityDeductionMode.QuantityKilograms, null, 10m);
        Action excessivePercentage = () => WeighingDeductionCalculator.Calculate(10m, Array.Empty<decimal>(),
            QualityDeductionMode.Percentage, 101m, null);
        Action negativeLine = () => WeighingDeductionCalculator.Calculate(10m, new[] { 2m, -1m },
            QualityDeductionMode.None, null, null);

        excessiveBags.Should().Throw<InvalidOperationException>();
        excessiveQuality.Should().Throw<InvalidOperationException>();
        excessivePercentage.Should().Throw<ArgumentException>();
        negativeLine.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void DuplicateBagType_IsRejected()
    {
        var bag = Bag(1, "JUTE", 100m);
        var lines = new[]
        {
            WeighTransactionBagLine.Create(10, bag, 1, true),
            WeighTransactionBagLine.Create(10, bag, 2, false)
        };

        Action act = () => WeighTransactionBagDetail.CreateFromLines(
            10, 100m, 0m, lines, QualityDeductionMode.None, null, null);

        act.Should().Throw<InvalidOperationException>().WithMessage("*same bag type*");
    }

    [Fact]
    public void NewInactiveBagCannotBeSelected()
    {
        var bag = Bag(1, "JUTE", 100m);
        bag.Deactivate();
        Action act = () => WeighTransactionBagLine.Create(10, bag, 1, false);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void SnapshotDoesNotChangeWhenBagMasterChanges()
    {
        var bag = Bag(1, "JUTE", 100m);
        var line = WeighTransactionBagLine.Create(10, bag, 100, true);
        bag.Deactivate();
        bag.Update("JUTE", "Jute changed", 200m);

        line.BagNameSnapshot.Should().Be("JUTE");
        line.BagUnitWeightGrams.Should().Be(100m);
        line.DeductionKilograms.Should().Be(10m);
    }

    private static Bag Bag(int id, string code, decimal grams)
    {
        var bag = TruckMate.Domain.Entities.Bag.Create(code, code, grams, isActive: true);
        typeof(TruckMate.Domain.Entities.Bag).GetProperty(nameof(TruckMate.Domain.Entities.Bag.Id))!
            .SetValue(bag, id);
        return bag;
    }
}
