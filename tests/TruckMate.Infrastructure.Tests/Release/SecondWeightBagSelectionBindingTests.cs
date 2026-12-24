using FluentAssertions;

namespace TruckMate.Infrastructure.Tests.Release;

/// <summary>
/// Regression guard for the Second Weight bag grid. A ComboBox inside a DataGrid row is part of the row's BindingGroup, so a
/// SelectedItem binding without an explicit PropertyChanged trigger is never pushed to the view model: the ComboBox shows
/// "Bag 1" but BagLineEntryViewModel.SelectedBag stays null (Unit blank, Deduction 0.000, Final Net blank, Save Final disabled).
/// Verified with a headless WPF reproduction: with the explicit trigger Bag 1 gives 150.000 g / 0.300 kg and Bag 2 190.000 g / 0.380 kg.
/// </summary>
public sealed class SecondWeightBagSelectionBindingTests
{
    [Fact]
    public void SecondWeightBagTypeComboBox_PushesTheSelectionToTheViewModelImmediately()
    {
        var xaml = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "Views", "Transactions", "SecondWeightWindow.xaml");

        xaml.Should().Contain("SelectedItem=\"{Binding SelectedBag, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"");
        xaml.Should().NotContain("SelectedItem=\"{Binding SelectedBag, Mode=TwoWay}\"");
    }

    [Fact]
    public void FirstWeightBagTypeComboBox_PushesTheSelectionToTheViewModelImmediately()
    {
        var xaml = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "Views", "Transactions", "FirstWeightWindow.xaml");

        xaml.Should().Contain("SelectedItem=\"{Binding SelectedBag, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"");
        xaml.Should().NotContain("SelectedItem=\"{Binding SelectedBag, Mode=TwoWay}\"");
    }

    [Fact]
    public void BagLineEntryViewModel_ComputesUnitAndDeductionFromTheSelectedBag()
    {
        var source = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Transactions", "BagLineEntryViewModel.cs");

        source.Should().Contain("count * SelectedBag.UnitWeightGrams / 1000m");
        source.Should().Contain("OnPropertyChanged(nameof(UnitWeightText))");
        source.Should().Contain("OnPropertyChanged(nameof(DeductionKilograms))");
    }

    private static string ReadRepoFile(params string[] relativeParts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        directory.Should().NotBeNull("the test must run from inside the repository (TruckMate.sln not found)");
        return File.ReadAllText(Path.Combine(new[] { directory!.FullName }.Concat(relativeParts).ToArray()));
    }
}
