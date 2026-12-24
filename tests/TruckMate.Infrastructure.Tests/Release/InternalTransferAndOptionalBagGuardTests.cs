using FluentAssertions;

namespace TruckMate.Infrastructure.Tests.Release;

/// <summary>Source guards for the WPF parts that cannot run here: the Internal Transfer radio and the optional Bag / Quality rules.</summary>
public sealed class InternalTransferAndOptionalBagGuardTests
{
    [Fact]
    public void FirstWeightWindow_OffersInOutAndInternalTransfer_InTheSameModeGroup()
    {
        var xaml = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "Views", "Transactions", "FirstWeightWindow.xaml");

        xaml.Should().Contain("Content=\"IN\"");
        xaml.Should().Contain("Content=\"OUT\"");
        xaml.Should().Contain("Content=\"Internal Transfer\"");
        xaml.Should().Contain("IsChecked=\"{Binding IsInternalTransfer, Mode=TwoWay}\"");
        global::System.Text.RegularExpressions.Regex.Matches(xaml, "GroupName=\"TransactionMode\"").Count.Should().Be(3);
    }

    [Fact]
    public void FirstWeightViewModel_SavesTheSelectedDirection_IncludingInternalTransfer()
    {
        var source = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Transactions", "FirstWeightViewModel.cs");

        source.Should().Contain("IsInternalTransfer");
        source.Should().Contain("SetDirection(DirectionType.IT)");
        source.Should().Contain("DirectionType = _direction,");
        source.Should().Contain(".Add(" + "\"Direction\"" + ", _direction)");
        source.Should().Contain("var currentDirection = _direction;");
    }

    [Fact]
    public void SecondWeightViewModel_DoesNotRequireABagTypeOrAQualityDeduction()
    {
        var source = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Transactions", "SecondWeightViewModel.cs");

        source.Should().NotContain("At least one Bag Type is required to complete this transaction.\";\n            return false;");
        source.Should().NotContain("BagLines.Count == 0 && QualityMode != QualityDeductionMode.None");
        source.Should().Contain("Bag Types are optional");
    }

    [Fact]
    public void PdfAndTicket_ShowInternalTransferInsteadOfOut()
    {
        ReadRepoFile("src", "TruckMate.Infrastructure", "Pdf", "QuestPdfGenerator.cs").Should().Contain("\"INTERNAL TRANSFER\"");
        ReadRepoFile("src", "TruckMate.Presentation.Wpf", "Services", "Printing", "TicketPrintDocumentBuilder.cs").Should().Contain("\"IT\" => \"INTERNAL TRANSFER\"");
        ReadRepoFile("src", "TruckMate.Application", "Printing", "TicketPrintRequestFactory.cs").Should().Contain("DirectionType.ToDisplayText()");
        ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Operator", "OperatorReportsViewModel.cs").Should().NotContain("== DirectionType.GR ? \"IN\" : \"OUT\"");
        ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Admin", "AdminReportsViewModel.cs").Should().NotContain("== DirectionType.GR ? \"IN\" : \"OUT\"");
    }

    private static string ReadRepoFile(params string[] relativeParts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TruckMate.sln")))
            directory = directory.Parent;

        directory.Should().NotBeNull("the test must run from inside the repository (TruckMate.sln not found)");
        return File.ReadAllText(Path.Combine(new[] { directory!.FullName }.Concat(relativeParts).ToArray())).Replace("\r\n", "\n");
    }
}
