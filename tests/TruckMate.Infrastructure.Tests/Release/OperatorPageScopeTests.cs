using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Tests.Release;

/// <summary>
/// The Operator window used to keep one tracked DbContext alive for the whole login and share it between every page.
/// These tests pin the replacement design: every page visit has its own short-lived scope (and therefore its own
/// DbContext), which is disposed when the page is left.
/// </summary>
public sealed class OperatorPageScopeTests
{
    private static readonly string[] ScopedOperatorPages =
    {
        "TransactionsPage",
        "ReprintPage",
        "ReportsPage",
        "PdfTicketsPage",
        "ErpMasterDataSyncView",
        "OperatorErpQueuePage"
    };

    [Fact]
    public void TwoScopes_NeverShareATrackedDbContext_AndOneScopeKeepsItsOwn()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=.\\SQLEXPRESS;Database=TruckMate_Scope_Test;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var first = firstScope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
        var firstAgain = firstScope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<TruckMateDbContext>();

        firstAgain.Should().BeSameAs(first, "one page visit uses one context");
        second.Should().NotBeSameAs(first, "two page visits must never share a tracked context");
    }

    [Fact]
    public void OperatorViewModel_TakesPageFactories_NotLongLivedPageInstances()
    {
        var source = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Operator", "OperatorViewModel.cs");

        foreach (var page in ScopedOperatorPages)
        {
            source.Should().Contain($"Func<{page}>", $"{page} must be created per visit through a scope factory");
            source.Should().NotContain($"private readonly {page} ", $"{page} must not be held for the whole login");
        }

        source.Should().Contain("private readonly OperationPage _operationPage",
            "only the Operation page belongs to the window itself");
    }

    [Fact]
    public void EveryScopedOperatorPage_HasASingleScopeFactoryRegistration()
    {
        var app = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "App.xaml.cs");

        foreach (var page in ScopedOperatorPages)
        {
            var registration = $"services.AddTransient<Func<{page}>>(_ => CreateElementFactory<{page}>());";
            app.Split(registration).Length.Should().Be(2, $"{page} needs exactly one scope factory registration");
        }
    }

    [Fact]
    public void ReprintViewModel_DoesNotAutoSelectARowOrLoadTheWholeHistory()
    {
        var source = ReadRepoFile("src", "TruckMate.Presentation.Wpf", "ViewModels", "Operator", "OperatorReprintViewModel.cs");

        source.Should().Contain("SelectedTransaction = null;");
        source.Should().NotContain("SelectedTransaction = Transactions.FirstOrDefault();");
        source.Should().Contain("status: TransactionStatus.Completed");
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
