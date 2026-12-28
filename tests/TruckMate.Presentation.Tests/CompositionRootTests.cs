using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.DependencyInjection;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Hardware.Lights;
using TruckMate.Presentation.Wpf;
using TruckMate.Presentation.Wpf.ViewModels.Operator;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

namespace TruckMate.Presentation.Tests;

/// <summary>
/// Builds the real application composition (Application + Infrastructure + the WPF registrations from App.xaml.cs) and
/// resolves the view models whose constructors changed, so a missing registration is caught here and not at run time.
/// </summary>
public sealed class CompositionRootTests
{
    private static ServiceProvider BuildRealComposition()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\unused;Database=unused;Trusted_Connection=True",
                ["SuperAdmin:Username"] = "MASTERADMIN"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);

        // The same private registration method the application runs at start-up.
        typeof(App)
            .GetMethod("RegisterPresentation", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { services, configuration });

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    public Task OperationPageViewModel_Resolves_WithTheSharedAnprService() => WpfTestHost.RunAsync(() =>
    {
        using var provider = BuildRealComposition();
        using var scope = provider.CreateScope();

        using var viewModel = scope.ServiceProvider.GetRequiredService<OperationPageViewModel>();

        viewModel.IsAnprEnabled.Should().BeFalse("ANPR is disabled until configured");
        viewModel.HasAnprSuggestion.Should().BeFalse();
        provider.GetRequiredService<IAnprCameraService>().Should().BeSameAs(provider.GetRequiredService<AnprCameraService>());
        provider.GetRequiredService<IAnprSnapshotProvider>().Should().BeSameAs(provider.GetRequiredService<AnprCameraService>());
        provider.GetRequiredService<IAnprTransactionSnapshotService>().Should().NotBeNull();
    });

    [Fact]
    public Task SuperAdminSettingsViewModel_Resolves_WithItsAnprSection() => WpfTestHost.RunAsync(() =>
    {
        using var provider = BuildRealComposition();
        using var scope = provider.CreateScope();

        using var viewModel = scope.ServiceProvider.GetRequiredService<SuperAdminSettingsViewModel>();

        viewModel.AnprSettings.Should().NotBeNull();
        viewModel.AnprSettings.StatusText.Should().Be("Disabled");
        viewModel.AnprSettings.IsEnabled.Should().BeFalse();

        viewModel.TrafficLightSettings.Should().NotBeNull();
        viewModel.TrafficLightSettings.StatusText.Should().Be("Disabled");
        viewModel.TrafficLightSettings.IsEnabled.Should().BeFalse();
        provider.GetRequiredService<ITrafficLightService>().Should().BeSameAs(provider.GetRequiredService<SerialTrafficLightController>());
        provider.GetRequiredService<ITrafficLightController>().Should().BeSameAs(provider.GetRequiredService<SerialTrafficLightController>());
    });

    [Fact]
    public Task GatePassErpScreen_AndTheExtendedSyncMonitor_Resolve() => WpfTestHost.RunAsync(() =>
    {
        using var provider = BuildRealComposition();
        using var scope = provider.CreateScope();

        using var viewModel = scope.ServiceProvider.GetRequiredService<SuperAdminGatePassErpViewModel>();
        using var monitor = scope.ServiceProvider.GetRequiredService<TruckMate.Presentation.Wpf.ViewModels.Shared.ErpSyncMonitorViewModel>();
        var view = scope.ServiceProvider.GetRequiredService<TruckMate.Presentation.Wpf.Views.SuperAdmin.SuperAdminGatePassErpView>();
        provider.GetRequiredService<Func<TruckMate.Presentation.Wpf.Views.SuperAdmin.SuperAdminGatePassErpView>>().Should().NotBeNull();

        viewModel.Editor.Endpoints.Should().HaveCount(7);
        monitor.StatusOptions.Should().Contain("NeedsReview");
        view.DataContext.Should().BeOfType<SuperAdminGatePassErpViewModel>();
    });

    [Fact]
    public Task TheHostWouldStartTheAnprService_ExactlyOnce() => WpfTestHost.RunAsync(() =>
    {
        using var provider = BuildRealComposition();

        provider.GetServices<IHostedService>().OfType<AnprHostedService>().Should().ContainSingle();
        provider.GetServices<IHostedService>().OfType<TrafficLightHostedService>().Should().ContainSingle();
    });
}
