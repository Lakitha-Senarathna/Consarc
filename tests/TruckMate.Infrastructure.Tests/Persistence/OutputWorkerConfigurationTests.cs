using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Erp;
using TruckMate.Infrastructure.Jobs;
using TruckMate.Infrastructure.Mobile;

namespace TruckMate.Infrastructure.Tests.Persistence;

public sealed class OutputWorkerConfigurationTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData(null, true)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    public void OutputJobsEnabled_ParsesTheDeploymentSetting(string? value, bool expected)
    {
        OutputWorkerSettings.IsEnabled(Configuration(value)).Should().Be(expected);
    }

    [Fact]
    public void Describe_StatesTheDesignatedStationRule()
    {
        OutputWorkerSettings.Describe(Configuration("true")).Should().Contain("RUNS");
        OutputWorkerSettings.Describe(Configuration("false")).Should().Contain("does NOT run");
    }

    [Fact]
    public void WhenEnabled_BothPrintAndPdfWorkersAreRegistered()
    {
        var workers = RegisteredWorkers(Configuration("true"));

        workers.Should().Contain(typeof(TicketPrintJobWorker));
        workers.Should().Contain(typeof(PdfGenerationJobWorker));
    }

    [Fact]
    public void WhenDisabled_BothPrintAndPdfWorkersAreOmitted_ButTheErpAndMobileWorkersStay()
    {
        var workers = RegisteredWorkers(Configuration("false"));

        workers.Should().NotContain(typeof(TicketPrintJobWorker));
        workers.Should().NotContain(typeof(PdfGenerationJobWorker));
        workers.Should().Contain(typeof(ErpSyncBackgroundService), "the ERP outbox has its own RowVersion claim");
        workers.Should().Contain(typeof(MobileSyncBackgroundService));
    }

    private static IConfiguration Configuration(string? outputJobsEnabled)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] =
                "Server=.\\SQLEXPRESS;Database=TruckMate_Worker_Config_Test;Trusted_Connection=True;TrustServerCertificate=True"
        };
        if (outputJobsEnabled is not null)
            values[OutputWorkerSettings.ConfigurationKey] = outputJobsEnabled;

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static IReadOnlyCollection<Type?> RegisteredWorkers(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);

        return services
            .Where(x => x.ServiceType == typeof(IHostedService))
            .Select(x => x.ImplementationType)
            .ToArray();
    }
}
