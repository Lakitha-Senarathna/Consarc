using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.DependencyInjection;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.DependencyInjection;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>Checks the dependency injection wiring of the ANPR feature without starting any host or connecting anywhere.</summary>
public sealed class AnprRegistrationTests
{
    private static ServiceProvider BuildProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\unused;Database=unused;Trusted_Connection=True"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }

    [Fact]
    public void AnprService_IsASingleton_SharedThroughTheInterface()
    {
        using var provider = BuildProvider();

        var concrete = provider.GetRequiredService<AnprCameraService>();
        var viaInterface = provider.GetRequiredService<IAnprCameraService>();

        viaInterface.Should().BeSameAs(concrete, "there must be exactly one camera connection manager");
        provider.GetRequiredService<AnprCameraService>().Should().BeSameAs(concrete);
    }

    [Fact]
    public void AnprHostedService_IsRegistered_ExactlyOnce()
    {
        using var provider = BuildProvider();

        provider.GetServices<IHostedService>().OfType<AnprHostedService>().Should().ContainSingle();
    }

    [Fact]
    public void ConfigurationService_ResolvesPerScope_AndSharesTheSingletonCamera()
    {
        using var provider = BuildProvider();
        using var scopeA = provider.CreateScope();
        using var scopeB = provider.CreateScope();

        var a = scopeA.ServiceProvider.GetRequiredService<AnprConfigurationService>();
        var b = scopeB.ServiceProvider.GetRequiredService<AnprConfigurationService>();

        a.Should().NotBeSameAs(b);
        a.GetStatus().Should().BeSameAs(b.GetStatus());
    }

    [Fact]
    public void SettingsStore_IsTheProtectedFileStore()
    {
        using var provider = BuildProvider();

        provider.GetRequiredService<IAnprSettingsStore>().Should().BeOfType<AnprSettingsFileStore>();
    }

    [Fact]
    public void Resolving_TheAnprServices_DoesNotStartAnything()
    {
        using var provider = BuildProvider();

        var service = provider.GetRequiredService<AnprCameraService>();

        service.ActiveListenerCount.Should().Be(0);
        service.ConnectionAttempts.Should().Be(0);
        service.Status.State.Should().Be(TruckMate.Application.Anpr.AnprConnectionState.Disabled);
    }
}
