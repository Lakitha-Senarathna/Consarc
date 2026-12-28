using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Files;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.Files;
using TruckMate.Infrastructure.Erp;
using TruckMate.Infrastructure.Hardware.Barrier;
using TruckMate.Infrastructure.Hardware.Cameras;
using TruckMate.Infrastructure.Hardware.Indicator;
using TruckMate.Infrastructure.Hardware.Indicator.Agent;
using TruckMate.Infrastructure.Hardware.Indicator.Reporting;
using TruckMate.Infrastructure.Hardware.Indicator.Resolvers;
using TruckMate.Infrastructure.Hardware.Indicator.State;
using TruckMate.Infrastructure.Hardware.Lights;
using TruckMate.Infrastructure.Jobs;
using TruckMate.Infrastructure.Mobile;
using TruckMate.Infrastructure.Caching;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.Repositories;
using TruckMate.Infrastructure.Pdf;
using TruckMate.Infrastructure.Printing;
using TruckMate.Infrastructure.Security;
using TruckMate.Infrastructure.System;
using TruckMate.Infrastructure.Time;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Http;
using System.Net;

namespace TruckMate.Infrastructure.DependencyInjection;

public static class InfrastructureServiceRegistration
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

        var connectionInfo = GetSafeConnectionInfo(connectionString);
        global::System.Diagnostics.Trace.TraceInformation(
            $"TruckMate database target: Server={connectionInfo.Server}; Database={connectionInfo.Database}; MdfPath={connectionInfo.MdfPath}");

        void ConfigureDbContext(IServiceProvider serviceProvider, DbContextOptionsBuilder options)
        {
            options.AddInterceptors(new AuditTimestampInterceptor(serviceProvider.GetRequiredService<IDateTimeProvider>()));
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsAssembly(typeof(TruckMateDbContext).Assembly.FullName);
                sql.EnableRetryOnFailure(
                    maxRetryCount: 3,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorNumbersToAdd: null);
            });
        }

        services.AddDbContextFactory<TruckMateDbContext>(ConfigureDbContext);

        // LocalDB start-up: instance check, then explicit MDF/LDF creation or re-attach, before EF Core migrations run.
        services.AddSingleton<global::TruckMate.Infrastructure.Persistence.LocalDb.ILocalDbCli,
            global::TruckMate.Infrastructure.Persistence.LocalDb.SqlLocalDbCli>(_ => new global::TruckMate.Infrastructure.Persistence.LocalDb.SqlLocalDbCli());
        services.AddSingleton<global::TruckMate.Infrastructure.Persistence.LocalDb.LocalDbInstanceManager>();
        services.AddSingleton(new global::TruckMate.Infrastructure.Persistence.LocalDb.LocalDbProvisionerOptions
        {
            DatabaseDirectory = TruckMateRuntimePaths.DatabaseDirectory
        });
        services.AddSingleton<global::TruckMate.Infrastructure.Persistence.LocalDb.LocalDbDatabaseProvisioner>();
        services.AddSingleton<IMasterDataLookupCache, MasterDataLookupCache>();

        services.Configure<FileStorageOptions>(
            configuration.GetSection(FileStorageOptions.SectionName));

        services.Configure<SupabaseOptions>(
            configuration.GetSection(SupabaseOptions.SectionName));

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<TruckMate.Infrastructure.Persistence.Startup.StartupReadinessService>();

        services.AddScoped<IWeighTransactionRepository, WeighTransactionRepository>();
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<IMaterialRepository, MaterialRepository>();
        services.AddScoped<IBagRepository, BagRepository>();
        services.AddScoped<IWeighTransactionBagDetailRepository, WeighTransactionBagDetailRepository>();
        services.AddScoped<IErpIntegrationProfileRepository, ErpIntegrationProfileRepository>();
        services.AddScoped<IErpMasterDataSyncRunRepository, ErpMasterDataSyncRunRepository>();
        services.AddScoped<IErpSyncOutboxRepository, ErpSyncOutboxRepository>();
        services.AddScoped<IErpSyncAttemptHistoryRepository, ErpSyncAttemptHistoryRepository>();
        services.AddScoped<ITransporterRepository, TransporterRepository>();
        services.AddScoped<IDriverRepository, DriverRepository>();
        services.AddScoped<IVehicleRepository, VehicleRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IPermissionRepository, PermissionRepository>();
        services.AddScoped<ICompanyProfileRepository, CompanyProfileRepository>();
        services.AddScoped<IServiceToggleRepository, ServiceToggleRepository>();
        services.AddScoped<ICameraSettingRepository, CameraSettingRepository>();
        services.AddScoped<IIndicatorSettingRepository, IndicatorSettingRepository>();
        services.AddScoped<IAuditTrailRepository, AuditTrailRepository>();
        services.AddScoped<IHardwareLogRepository, HardwareLogRepository>();
        services.AddScoped<ITicketPrintJobRepository, TicketPrintJobRepository>();
        services.AddScoped<IPdfGenerationJobRepository, PdfGenerationJobRepository>();
        services.AddScoped<ISystemLicenseRepository, SystemLicenseRepository>();
        services.AddScoped<ISuperAdminAccessStateRepository, SuperAdminAccessStateRepository>();
        services.AddScoped<ISystemErrorReportRepository, SystemErrorReportRepository>();
        services.AddScoped<IBugReportRepository, BugReportRepository>();
        services.AddScoped<IPrinterSettingRepository, PrinterSettingRepository>();

        services.AddSingleton<IPasswordHasher, BCryptPasswordHasher>();
        services.AddSingleton<ISecretProtector, WindowsDpapiSecretProtector>();

        services.AddSingleton<WpfUserContext>();
        services.AddSingleton<IUserContext>(sp => sp.GetRequiredService<WpfUserContext>());

        services.AddScoped<IFileStorage, LocalFileStorage>();
        services.AddScoped<IFilePathProvider, WeighbridgeFilePathProvider>();

        services.AddScoped<ICameraService, MockCameraService>();
        services.AddScoped<IBarrierController, MockBarrierController>();

        // ESP32 serial traffic light controller (disabled until configured in SuperAdmin Settings).
        services.AddSingleton<ISerialPortEnumerator, SystemSerialPortEnumerator>();
        services.AddSingleton<ITrafficLightSettingsStore>(_ =>
            new TrafficLightSettingsFileStore(TruckMateRuntimePaths.TrafficLightSettingsFile));
        services.AddSingleton<SerialTrafficLightController>();
        services.AddSingleton<ITrafficLightService>(sp => sp.GetRequiredService<SerialTrafficLightController>());
        services.AddSingleton<ITrafficLightController>(sp => sp.GetRequiredService<SerialTrafficLightController>());
        services.AddHostedService<TrafficLightHostedService>();

        services.AddScoped<IPrintService, StubPrintService>();
        services.AddScoped<IPdfGenerator, QuestPdfGenerator>();

        services.AddScoped<IExceptionLogger, DatabaseExceptionLogger>();
        services.AddScoped<IOperationalHealthProbe, OperationalHealthProbe>();
        services.AddScoped<IDatabaseFailureClassifier, SqlServerDatabaseFailureClassifier>();
        services.AddScoped<IDatabaseBackupService, SqlServerDatabaseBackupService>();
        services.AddSingleton<IWorkerHealthRegistry, WorkerHealthRegistry>();
        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddSingleton<ISriLankaTimeZoneConverter, SriLankaTimeZoneConverter>();

        services.AddScoped<ITransactionNumberAllocator, TransactionNumberAllocator>();

        if (OperatingSystem.IsWindows())
        {
            services.AddScoped<IMachineIdentifierProvider, MachineIdentifierProvider>();
            services.AddScoped<IPrinterDiscoveryService, PrinterDiscoveryService>();
        }

        services.AddSingleton<IIndicatorStateStore, IndicatorStateStore>();
        services.AddScoped<IIndicatorReader, IndicatorStateReader>();
        services.AddSingleton<IIndicatorComponentResolver, IndicatorComponentResolver>();
        services.AddSingleton<IIndicatorErrorReporter, IndicatorErrorReporter>();
        services.AddSingleton<IIndicatorAgent, IndicatorAgent>();

        services.AddHttpClient<IMobileSyncClient, SupabaseMobileSyncClient>();
        services.AddHttpClient<IErpRestTestClient, ErpRestTestClient>();
        services.AddHttpClient<RestErpMasterDataTransport>();
        services.AddHttpClient(OdooWebJsonRpcMasterDataTransport.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            });
        services.AddScoped<IErpMasterDataTransport>(sp => sp.GetRequiredService<RestErpMasterDataTransport>());
        services.AddScoped<OdooWebJsonRpcMasterDataTransport>();
        services.AddScoped<IErpMasterDataTransport>(sp => sp.GetRequiredService<OdooWebJsonRpcMasterDataTransport>());
        services.AddScoped<IOdooWebJsonRpcMasterDataTransport>(sp => sp.GetRequiredService<OdooWebJsonRpcMasterDataTransport>());
        services.AddScoped<IErpMasterDataClient, ErpMasterDataClient>();
        services.AddHttpClient<IErpTransactionPostClient, ErpTransactionPostClient>();

        // ERP Gate Pass transport: no cookies, no redirects (a redirect would carry the API key to another host).
        services.AddHttpClient(GatePassApiClient.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            });
        services.AddScoped<IGatePassApiClient, GatePassApiClient>();
        services.AddScoped<IGatePassSettingsRepository, GatePassSettingsRepository>();
        services.AddScoped<IMobileSyncQueueService, MobileSyncQueueService>();

        // Ticket-print and PDF jobs are picked with a plain read-then-update (no atomic claim), so two stations
        // running these workers against one shared database could both take the same job. Deployment rule: exactly
        // ONE designated station runs them. Set "Workers:OutputJobsEnabled": "false" in appsettings.json on every
        // other station. Default (setting absent) keeps the single-PC behaviour unchanged.
        global::System.Diagnostics.Trace.TraceInformation(OutputWorkerSettings.Describe(configuration));
        if (OutputWorkerSettings.IsEnabled(configuration))
        {
            services.AddHostedService<TicketPrintJobWorker>();
            services.AddHostedService<PdfGenerationJobWorker>();
        }

        services.AddHostedService<MobileSyncBackgroundService>();
        services.AddHostedService<ErpSyncBackgroundService>();

        // ANPR camera (optional, disabled until configured). One singleton owns the single camera connection; the hosted
        // service starts it without blocking application start-up and stops it on shutdown.
        services.AddSingleton(new AnprSettingsFileOptions(
            TruckMateRuntimePaths.AnprSettingsFile,
            restrictFileAccess: true,
            // Optional: a Windows group of the people who operate this workstation. Default: local Users group.
            operatorGroup: configuration["Anpr:OperatorGroup"]));
        services.AddSingleton<AnprServiceOptions>();
        services.AddSingleton<IAnprEventLog>(_ => new FileAnprEventLog(TruckMateRuntimePaths.LogDirectory));
        services.AddSingleton<IAnprSettingsStore>(sp => new AnprSettingsFileStore(
            new AnprDpapiSecretProtector(),
            sp.GetRequiredService<AnprSettingsFileOptions>()));
        services.AddSingleton<AnprCameraService>();
        services.AddSingleton<IAnprCameraService>(sp => sp.GetRequiredService<AnprCameraService>());
        services.AddSingleton<IAnprSnapshotProvider>(sp => sp.GetRequiredService<AnprCameraService>());
        services.AddSingleton<IAnprImageResizer, SystemDrawingAnprImageResizer>();
        services.AddSingleton<IAnprTransactionSnapshotService>(sp => new AnprTransactionSnapshotService(
            sp.GetRequiredService<IAnprSnapshotProvider>(),
            sp.GetRequiredService<IAnprImageResizer>(),
            TruckMateRuntimePaths.SnapshotsDirectory,
            sp.GetService<Microsoft.Extensions.Logging.ILogger<AnprTransactionSnapshotService>>()));
        services.AddHostedService<AnprHostedService>();

        return services;
    }

    private static (string Server, string Database, string MdfPath) GetSafeConnectionInfo(string connectionString)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            return (
                string.IsNullOrWhiteSpace(builder.DataSource) ? "<not specified>" : builder.DataSource,
                string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "<not specified>" : builder.InitialCatalog,
                string.IsNullOrWhiteSpace(builder.AttachDBFilename) ? "<not specified>" : builder.AttachDBFilename);
        }
        catch
        {
            return ("<invalid connection string>", "<invalid connection string>", "<invalid connection string>");
        }
    }
}



//using Microsoft.EntityFrameworkCore;
//using Microsoft.Extensions.Configuration;
//using Microsoft.Extensions.DependencyInjection;
//using TruckMate.Application.Abstractions.Files;
//using TruckMate.Application.Abstractions.Hardware;
//using TruckMate.Application.Abstractions.Pdf;
//using TruckMate.Application.Abstractions.Persistence;
//using TruckMate.Application.Abstractions.Printing;
//using TruckMate.Application.Abstractions.Security;
//using TruckMate.Infrastructure.Files;
//using TruckMate.Infrastructure.Hardware.Barrier;
//using TruckMate.Infrastructure.Hardware.Cameras;
//using TruckMate.Infrastructure.Hardware.Indicator;
//using TruckMate.Infrastructure.Hardware.Lights;
//using TruckMate.Infrastructure.Persistence;
//using TruckMate.Infrastructure.Persistence.Repositories;
//using TruckMate.Infrastructure.Pdf;
//using TruckMate.Infrastructure.Printing;
//using TruckMate.Infrastructure.Security;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Infrastructure.System;
//using TruckMate.Infrastructure.Hardware.Indicator.Agent;
//using TruckMate.Infrastructure.Hardware.Indicator.Reporting;
//using TruckMate.Infrastructure.Hardware.Indicator.Resolvers;
//using TruckMate.Infrastructure.Hardware.Indicator.State;
//using TruckMate.Infrastructure.Jobs;
//using TruckMate.Application.Abstractions.Mobile;
//using TruckMate.Infrastructure.Mobile;

//namespace TruckMate.Infrastructure.DependencyInjection;

//public static class InfrastructureServiceRegistration
//{
//    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
//    {
//        //var connectionString = configuration.GetConnectionString("DefaultConnection");
//        //if (string.IsNullOrWhiteSpace(connectionString))
//        //    throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

//        var connectionString = configuration.GetConnectionString("DefaultConnection");
//        if (string.IsNullOrWhiteSpace(connectionString))
//            throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");


//        services.AddDbContext<TruckMateDbContext>(options =>
//        {
//            options.UseSqlServer(connectionString, sql =>
//            {
//                sql.MigrationsAssembly(typeof(TruckMateDbContext).Assembly.FullName);
//                sql.EnableRetryOnFailure(5);
//            });
//        });

//        services.Configure<FileStorageOptions>(
//            configuration.GetSection(FileStorageOptions.SectionName));

//        services.AddScoped<IUnitOfWork, UnitOfWork>();

//        services.AddScoped<IWeighTransactionRepository, WeighTransactionRepository>();
//        services.AddScoped<ISupplierRepository, SupplierRepository>();
//        services.AddScoped<IMaterialRepository, MaterialRepository>();
//        services.AddScoped<ITransporterRepository, TransporterRepository>();
//        services.AddScoped<IDriverRepository, DriverRepository>();
//        services.AddScoped<IVehicleRepository, VehicleRepository>();
//        services.AddScoped<IUserRepository, UserRepository>();
//        services.AddScoped<IRoleRepository, RoleRepository>();
//        services.AddScoped<IPermissionRepository, PermissionRepository>();
//        services.AddScoped<ICompanyProfileRepository, CompanyProfileRepository>();
//        services.AddScoped<IServiceToggleRepository, ServiceToggleRepository>();
//        services.AddScoped<ICameraSettingRepository, CameraSettingRepository>();
//        services.AddScoped<IIndicatorSettingRepository, IndicatorSettingRepository>();
//        services.AddScoped<IAuditTrailRepository, AuditTrailRepository>();
//        services.AddScoped<IHardwareLogRepository, HardwareLogRepository>();
//        services.AddScoped<ITicketPrintJobRepository, TicketPrintJobRepository>();
//        services.AddScoped<IPdfGenerationJobRepository, PdfGenerationJobRepository>();

//        services.AddSingleton<IPasswordHasher, BCryptPasswordHasher>();

//        services.AddSingleton<WpfUserContext>();
//        services.AddSingleton<IUserContext>(sp => sp.GetRequiredService<WpfUserContext>());

//        services.AddScoped<IFileStorage, LocalFileStorage>();
//        services.AddScoped<IFilePathProvider, WeighbridgeFilePathProvider>();

//        services.AddScoped<ICameraService, MockCameraService>();
//        services.AddScoped<IBarrierController, MockBarrierController>();
//        services.AddScoped<ITrafficLightController, MockTrafficLightController>();

//        services.AddScoped<IPdfGenerator, StubPdfGenerator>();
//        services.AddScoped<IPrintService, StubPrintService>();
//        services.AddScoped<IPdfGenerator, QuestPdfGenerator>();

//        services.AddScoped<ISystemLicenseRepository, SystemLicenseRepository>();
//        services.AddScoped<ISuperAdminAccessStateRepository, SuperAdminAccessStateRepository>();
//        services.AddScoped<ISystemErrorReportRepository, SystemErrorReportRepository>();
//        services.AddScoped<IBugReportRepository, BugReportRepository>();
//        services.AddScoped<IExceptionLogger, DatabaseExceptionLogger>();
//        services.AddScoped<IOperationalHealthProbe, OperationalHealthProbe>();
//        services.AddScoped<IDatabaseFailureClassifier, SqlServerDatabaseFailureClassifier>();

//        services.AddScoped<IUnitOfWork, UnitOfWork>();
//        services.AddScoped<IPrinterSettingRepository, PrinterSettingRepository>();

//        services.AddScoped<ITransactionNumberAllocator, TransactionNumberAllocator>();
//        services.AddHostedService<TicketPrintJobWorker>();
//        services.AddHostedService<PdfGenerationJobWorker>();

//        if (OperatingSystem.IsWindows())
//        {
//            services.AddScoped<IMachineIdentifierProvider, MachineIdentifierProvider>();
//            services.AddScoped<IPrinterDiscoveryService, PrinterDiscoveryService>();
//        }

//        //Indicator Agent 
//        services.AddSingleton<IIndicatorStateStore, IndicatorStateStore>();
//        services.AddScoped<IIndicatorReader, IndicatorStateReader>();
//        services.AddSingleton<IIndicatorComponentResolver, IndicatorComponentResolver>();
//        services.AddSingleton<IIndicatorErrorReporter, IndicatorErrorReporter>();
//        services.AddSingleton<IIndicatorAgent, IndicatorAgent>();

//        services.Configure<SupabaseOptions>(configuration.GetSection(SupabaseOptions.SectionName));

//        services.AddHttpClient<IMobileSyncClient, SupabaseMobileSyncClient>();
//        services.AddScoped<IMobileSyncQueueService, MobileSyncQueueService>();

//        services.AddHostedService<MobileSyncBackgroundService>();

//        return services;
//    }
//}
