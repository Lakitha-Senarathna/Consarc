using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Tests.Entities;

/// <summary>Bag and quality deductions are optional: Final Net = Scale Net - Bag Deduction - Quality Deduction.</summary>
public sealed class OptionalBagAndQualityDeductionTests
{
    [Fact]
    public void NoBags_NoQuality_FinalNetEqualsScaleNet()
    {
        var detail = WeighTransactionBagDetail.CreateWithoutBags(
            10, 500m, 1500m, QualityDeductionMode.None, null, null);

        detail.ScaleNetWeightKilograms.Should().Be(1000m);
        detail.BagDeductionKilograms.Should().Be(0m);
        detail.NetAfterBagDeductionKilograms.Should().Be(1000m);
        detail.QualityDeductionMode.Should().Be(QualityDeductionMode.None);
        detail.QualityDeductionKilograms.Should().Be(0m);
        detail.FinalNetWeightKilograms.Should().Be(1000m);
        detail.BagCount.Should().Be(0);
    }

    [Fact]
    public void NoBags_PercentageQuality_IsCalculatedOnTheScaleNet()
    {
        var detail = WeighTransactionBagDetail.CreateWithoutBags(
            10, 500m, 1500m, QualityDeductionMode.Percentage, 2m, null);

        detail.BagDeductionKilograms.Should().Be(0m);
        detail.QualityDeductionKilograms.Should().Be(20m);
        detail.FinalNetWeightKilograms.Should().Be(980m);
    }

    [Fact]
    public void NoBags_QuantityQuality_IsDeductedInKilograms()
    {
        var detail = WeighTransactionBagDetail.CreateWithoutBags(
            10, 500m, 1500m, QualityDeductionMode.QuantityKilograms, null, 12.5m);

        detail.QualityDeductionKilograms.Should().Be(12.5m);
        detail.FinalNetWeightKilograms.Should().Be(987.5m);
    }

    [Fact]
    public void NoBags_InvalidQuality_IsStillRejected()
    {
        var act = () => WeighTransactionBagDetail.CreateWithoutBags(
            10, 500m, 1500m, QualityDeductionMode.None, 2m, null);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void WithBags_TheExistingCalculationIsUnchanged()
    {
        var bag = TruckMate.Domain.Entities.Bag.Create("A1", "Bag 1", 150m, isActive: true);
        typeof(TruckMate.Domain.Entities.Bag).GetProperty(nameof(TruckMate.Domain.Entities.Bag.Id))!.SetValue(bag, 1);
        var lines = new[] { WeighTransactionBagLine.Create(10, bag, 2, true) };

        var detail = WeighTransactionBagDetail.CreateFromLines(
            10, 0m, 20m, lines, QualityDeductionMode.Percentage, 1m, null);

        detail.BagDeductionKilograms.Should().Be(0.300m);
        detail.NetAfterBagDeductionKilograms.Should().Be(19.700m);
        detail.QualityDeductionKilograms.Should().Be(0.197m);
        detail.FinalNetWeightKilograms.Should().Be(19.503m);
    }

    [Theory]
    [InlineData(DirectionType.GR, "IN")]
    [InlineData(DirectionType.GD, "OUT")]
    [InlineData(DirectionType.IT, "INTERNAL TRANSFER")]
    public void DirectionType_DisplaysAsInOutOrInternalTransfer(DirectionType direction, string expected)
    {
        direction.ToDisplayText().Should().Be(expected);
        DirectionTypeExtensions.ToDisplayText(direction.ToString()).Should().Be(expected);
    }

    [Fact]
    public void DirectionType_StoredValuesAreStable()
    {
        ((int)DirectionType.GR).Should().Be(1);
        ((int)DirectionType.GD).Should().Be(2);
        ((int)DirectionType.IT).Should().Be(3);
        DirectionTypeExtensions.ToDisplayText("something else").Should().Be("something else");
        DirectionTypeExtensions.ToDisplayText(null).Should().BeEmpty();
    }
}
