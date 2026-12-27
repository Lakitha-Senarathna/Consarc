using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Features.Audit.Services;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Application.Features.Bags.Services;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Application.Features.Hardware.Services;
using TruckMate.Application.Features.MasterData.Services;
using TruckMate.Application.Features.Reports.Services;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.SuperAdmin.Services;
using TruckMate.Application.Features.System.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Services;

namespace TruckMate.Application.DependencyInjection;

public static class ApplicationServiceRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<TransactionApplicationService>();
        services.AddScoped<ITransactionOutputJobService, TransactionOutputJobService>();

        services.AddScoped<SupplierAppService>();
        services.AddScoped<MaterialAppService>();
        services.AddScoped<TransporterAppService>();
        services.AddScoped<DriverAppService>();
        services.AddScoped<VehicleAppService>();

        services.AddScoped<SettingsAppService>();

        services.AddScoped<IAuthenticationService, AuthenticationAppService>();

        services.AddScoped<IWeightStabilityPolicy, WeightStabilityPolicy>();

        services.AddScoped<LicenseService>();

        services.AddScoped<UserManagementService>();

        services.AddScoped<SupplierManagementService>();

        services.AddScoped<MaterialManagementService>();

        services.AddScoped<IBagManagementService, BagManagementService>();
        services.AddScoped<ErpConfigurationService>();

        // ERP Gate Pass integration (disabled until a Super Admin configures and enables it).
        services.AddSingleton<IGatePassVerificationStore, GatePassVerificationStore>();
        services.AddScoped<GatePassSettingsService>();
        services.AddScoped<GatePassLookupService>();
        services.AddScoped<IGatePassSyncService, GatePassSyncService>();
        services.AddScoped<GatePassSyncProcessor>();
        services.AddScoped<GatePassJobAdminService>();
        services.AddScoped<IErpMasterDataSyncService, ErpMasterDataSyncService>();
        services.AddScoped<IErpOutboxService, ErpOutboxService>();
        services.AddScoped<IErpSyncQueueService, ErpSyncQueueService>();
        services.AddScoped<ErpInboundPreviewParser>();
        services.AddScoped<ErpTransactionPayloadBuilder>();
        services.AddSingleton<ErpOutboundFieldCatalog>();

        services.AddScoped<AnprConfigurationService>();
        services.AddScoped<TrafficLightConfigurationService>();

        services.AddScoped<SystemSettingsManagementService>();
        services.AddScoped<SettingsStartupValidationService>();

        services.AddScoped<AuditLogService>();

        services.AddScoped<SystemErrorReportService>();

        services.AddScoped<BugReportService>();
        services.AddScoped<SuperAdminDashboardService>();
        services.AddScoped<OutputJobRecoveryService>();

        services.AddScoped<ReportsService>();
        services.AddScoped<CompanyProfileService>();

        //services.AddScoped<IMobileSyncQueueService, MobileSyncQueueService>();

        return services;
    }
}
