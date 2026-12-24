using FluentAssertions;
using TruckMate.Domain.Entities;

namespace TruckMate.Domain.Tests.Entities;

public sealed class BagTests
{
    [Fact]
    public void Create_RejectsEmptyCode()
    {
        var act = () => Bag.Create(" ", "Jute Bag", 125.5m);

        act.Should().Throw<ArgumentException>()
            .WithMessage("*Bag code is required*");
    }

    [Fact]
    public void Create_RejectsEmptyName()
    {
        var act = () => Bag.Create("BAG001", " ", 125.5m);

        act.Should().Throw<ArgumentException>()
            .WithMessage("*Bag name is required*");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Create_RejectsNonPositiveWeight(string weightText)
    {
        var weight = decimal.Parse(weightText);

        var act = () => Bag.Create("BAG001", "Jute Bag", weight);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ActivateAndDeactivate_UpdateActiveState()
    {
        var bag = Bag.Create(" bag001 ", " Jute Bag ", 125.5m);

        bag.Code.Should().Be("bag001");
        bag.NormalizedCode.Should().Be("BAG001");
        bag.Name.Should().Be("Jute Bag");
        bag.IsActive.Should().BeFalse();

        bag.Activate();
        bag.IsActive.Should().BeTrue();

        bag.Deactivate();
        bag.IsActive.Should().BeFalse();
    }
}
