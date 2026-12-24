using FluentAssertions;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Domain.Tests.Entities;

/// <summary>Second Weight bag deduction: Count x BagWeightGrams / 1000, then quality on the post-bag net.</summary>
public sealed class SecondWeightBagDeductionTests
{
    [Fact]
    public void Bag1_150g_Count2_Deducts0point300Kg()
    {
        var line = WeighTransactionBagLine.Create(10, Bag(1, "A1", 150m), 2, false);

        line.BagUnitWeightGrams.Should().Be(150m);
        line.DeductionKilograms.Should().Be(0.300m);
    }

    [Fact]
    public void Bag1_Count2_ScaleNet20_QualityOnePercent_GivesFinalNet19point503()
    {
        var line = WeighTransactionBagLine.Create(10, Bag(1, "A1", 150m), 2, false);

        var result = WeighingDeductionCalculator.Calculate(
            20.000m, new[] { line.DeductionKilograms }, QualityDeductionMode.Percentage, 1m, null);

        line.DeductionKilograms.Should().Be(0.300m);
        result.NetAfterBagDeductionKilograms.Should().Be(19.700m);
        result.QualityDeductionKilograms.Should().Be(0.197m);
        result.FinalNetKilograms.Should().Be(19.503m);
    }

    [Fact]
    public void Bag2_190g_Count2_Deducts0point380Kg()
    {
        var line = WeighTransactionBagLine.Create(10, Bag(2, "A2", 190m), 2, false);

        line.BagUnitWeightGrams.Should().Be(190m);
        line.DeductionKilograms.Should().Be(0.380m);

        var result = WeighingDeductionCalculator.Calculate(
            20.000m, new[] { line.DeductionKilograms }, QualityDeductionMode.None, null, null);
        result.NetAfterBagDeductionKilograms.Should().Be(19.620m);
        result.FinalNetKilograms.Should().Be(19.620m);
    }

    [Fact]
    public void Bag1_AndBag2_Together_AddTheirDeductions()
    {
        var lines = new[]
        {
            WeighTransactionBagLine.Create(10, Bag(1, "A1", 150m), 2, false),
            WeighTransactionBagLine.Create(10, Bag(2, "A2", 190m), 2, false)
        };

        var result = WeighingDeductionCalculator.Calculate(
            20.000m, lines.Select(x => x.DeductionKilograms), QualityDeductionMode.None, null, null);

        lines.Sum(x => x.DeductionKilograms).Should().Be(0.680m);
        result.NetAfterBagDeductionKilograms.Should().Be(19.320m);
    }

    private static Bag Bag(int id, string code, decimal grams)
    {
        var bag = TruckMate.Domain.Entities.Bag.Create(code, $"Bag {id}", grams, isActive: true);
        typeof(TruckMate.Domain.Entities.Bag).GetProperty(nameof(TruckMate.Domain.Entities.Bag.Id))!
            .SetValue(bag, id);
        return bag;
    }
}
