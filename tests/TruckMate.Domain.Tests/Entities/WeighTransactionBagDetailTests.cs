using FluentAssertions;
using TruckMate.Domain.Entities;

namespace TruckMate.Domain.Tests.Entities;

public sealed class WeighTransactionBagDetailTests
{
    [Fact]
    public void Create_WithNullBagCount_GivesZeroDeduction()
    {
        var detail = WeighTransactionBagDetail.Create(1, 14500m, 4200m, null, null);

        detail.BagCount.Should().BeNull();
        detail.BagDeductionKilograms.Should().Be(0m);
        detail.ScaleNetWeightKilograms.Should().Be(10300m);
        detail.FinalNetWeightKilograms.Should().Be(10300m);
        detail.BagId.Should().BeNull();
    }

    [Fact]
    public void Create_WithZeroBagCount_GivesZeroDeduction()
    {
        var detail = WeighTransactionBagDetail.Create(1, 14500m, 4200m, 0, null);

        detail.BagCount.Should().Be(0);
        detail.BagDeductionKilograms.Should().Be(0m);
        detail.FinalNetWeightKilograms.Should().Be(detail.ScaleNetWeightKilograms);
    }

    [Fact]
    public void Create_ConvertsDecimalGramsToKilogramsAndCalculatesDeduction()
    {
        var bag = Bag.Create("BAG001", "Jute Bag", 125.500m, isActive: true);

        var detail = WeighTransactionBagDetail.Create(1, 14500m, 4200m, 3, bag);

        detail.BagUnitWeightGrams.Should().Be(125.500m);
        detail.BagUnitWeightKilograms.Should().Be(0.1255m);
        detail.BagDeductionKilograms.Should().Be(0.3765m);
        detail.ScaleNetWeightKilograms.Should().Be(10300m);
        detail.FinalNetWeightKilograms.Should().Be(10299.6235m);
        detail.BagCodeSnapshot.Should().Be("BAG001");
        detail.BagNameSnapshot.Should().Be("Jute Bag");
    }

    [Fact]
    public void Create_RejectsNegativeBagCount()
    {
        var act = () => WeighTransactionBagDetail.Create(1, 100m, 50m, -1, null);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Create_RejectsMissingBagWhenCountIsPositive()
    {
        var act = () => WeighTransactionBagDetail.Create(1, 100m, 50m, 1, null);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*active bag is required*");
    }

    [Fact]
    public void Create_RejectsInactiveBagWhenCountIsPositive()
    {
        var bag = Bag.Create("BAG001", "Jute Bag", 100m);

        var act = () => WeighTransactionBagDetail.Create(1, 100m, 50m, 1, bag);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*must be active*");
    }

    [Fact]
    public void Create_RejectsNegativeFinalNetWeight()
    {
        var bag = Bag.Create("BAG001", "Jute Bag", 1000m, isActive: true);

        var act = () => WeighTransactionBagDetail.Create(1, 10m, 5m, 6, bag);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Final net weight cannot be negative*");
    }
}
