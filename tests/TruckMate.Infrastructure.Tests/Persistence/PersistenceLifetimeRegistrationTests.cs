using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Erp;
using TruckMate.Infrastructure.Jobs;
using TruckMate.Infrastructure.Mobile;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.Repositories;

namespace TruckMate.Infrastructure.Tests.Persistence;

public sealed class PersistenceLifetimeRegistrationTests
{
    [Fact]
    public void AddInfrastructure_RegistersFactoryWithScopedContextAndRepositories()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=(localdb)\\MSSQLLocalDB;Database=TruckMate_Lifetime_Test;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddInfrastructure(configuration);

        var contextRegistration = services.Single(x => x.ServiceType == typeof(TruckMateDbContext));
        var factoryRegistration = services.Single(x => x.ServiceType == typeof(IDbContextFactory<TruckMateDbContext>));

        contextRegistration.Lifetime.Should().Be(ServiceLifetime.Scoped);
        factoryRegistration.Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Single(x => x.ServiceType == typeof(ISupplierRepository)).Lifetime
            .Should().Be(ServiceLifetime.Scoped);
        services.Single(x => x.ServiceType == typeof(IMaterialRepository)).Lifetime
            .Should().Be(ServiceLifetime.Scoped);
        services.Single(x => x.ServiceType == typeof(IBagRepository)).Lifetime
            .Should().Be(ServiceLifetime.Scoped);
    }

    [Theory]
    [InlineData(typeof(TicketPrintJobWorker))]
    [InlineData(typeof(PdfGenerationJobWorker))]
    [InlineData(typeof(MobileSyncBackgroundService))]
    [InlineData(typeof(ErpSyncBackgroundService))]
    public void HostedWorker_DoesNotCaptureDbContextOrRepository(Type workerType)
    {
        var parameters = workerType.GetConstructors().Single().GetParameters();

        parameters.Should().NotContain(parameter => parameter.ParameterType == typeof(TruckMateDbContext));
        parameters.Should().NotContain(parameter =>
            parameter.ParameterType.Namespace == typeof(ISupplierRepository).Namespace);
    }

    [Theory]
    [InlineData(typeof(SupplierRepository))]
    [InlineData(typeof(MaterialRepository))]
    [InlineData(typeof(BagRepository))]
    public void PageRepository_HasFactoryForIndependentReads(Type repositoryType)
    {
        var parameters = repositoryType.GetConstructors().Single().GetParameters();

        parameters.Should().Contain(parameter =>
            parameter.ParameterType == typeof(IDbContextFactory<TruckMateDbContext>));
        parameters.Should().Contain(parameter =>
            parameter.ParameterType == typeof(TruckMateDbContext));
    }
}
