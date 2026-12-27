using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DependencyInjection;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Persistence;
using TruckMate.Infrastructure.Persistence.LocalDb;
using TruckMate.Infrastructure.Persistence.Startup;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.Services.Printing;
using TruckMate.Presentation.Wpf.ViewModels;
using TruckMate.Presentation.Wpf.ViewModels.Admin;
using TruckMate.Presentation.Wpf.ViewModels.Audit;
using TruckMate.Presentation.Wpf.ViewModels.Operator;
using TruckMate.Presentation.Wpf.ViewModels.Shared;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;
using TruckMate.Presentation.Wpf.ViewModels.Transactions;
using TruckMate.Presentation.Wpf.Views;
using TruckMate.Presentation.Wpf.Views.Admin;
using TruckMate.Presentation.Wpf.Views.Audit;
using TruckMate.Presentation.Wpf.Views.Operator;
using TruckMate.Presentation.Wpf.Views.Operator.Pages;
using TruckMate.Presentation.Wpf.Views.Shared;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;
using TruckMate.Presentation.Wpf.Views.Transactions;

namespace TruckMate.Presentation.Wpf;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Global\TruckMate_Consarc_SingleInstance";
    private const string AppSettingsFileName = "appsettings.json";

    private IHost? _host;
    private Mutex? _singleInstanceMutex;
    private StartupProgressWindow? _startupProgress;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            if (!TryAcquireSingleInstance())
            {
                MessageBox.Show(
                    "TruckMate is already running.",
                    "TruckMate",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown();
                return;
            }

            RegisterGlobalExceptionHandlers();
            if (!TryEnsureProgramDataDirectories(out var programDataError))
            {
                MessageBox.Show(
                    programDataError,
                    "TruckMate Database",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown();
                return;
            }

            var configurationPath = Path.Combine(AppContext.BaseDirectory, AppSettingsFileName);
            await WriteStartupLogAsync($"Startup.ConfigurationPath Path={configurationPath}");
            await LogLegacyDataFolderNoticeAsync();

            var builder = Host.CreateApplicationBuilder();

            builder.Configuration
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile(AppSettingsFileName, optional: false, reloadOnChange: true);

            // Deployment control: true only on the ONE designated output (print/PDF) station.
            await WriteStartupLogAsync($"Startup.OutputWorkers {OutputWorkerSettings.Describe(builder.Configuration)}");

            builder.Services.AddApplication();
            builder.Services.AddInfrastructure(builder.Configuration);
            RegisterPresentation(builder.Services, builder.Configuration);

            _host = builder.Build();

            AsyncRelayCommand.UnhandledExceptionHandler = (exception, source) =>
                LogUnhandledAsync(
                    exception,
                    "Unhandled command exception",
                    source,
                    new ExceptionLogContext { MethodName = source });

            var scopeFactory = _host.Services.GetRequiredService<IServiceScopeFactory>();
            ShowStartupProgress();
            var databaseInitialization = await TryInitializeDatabaseAsync(scopeFactory, builder.Configuration);
            HideStartupProgress();
            if (!databaseInitialization.Succeeded)
            {
                MessageBox.Show(
                    databaseInitialization.UserMessage,
                    "TruckMate Database",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown();
                return;
            }

            await _host.StartAsync();

            var indicatorAgent = _host.Services.GetRequiredService<IIndicatorAgent>();

            // Show the Login window first: an offline/unreachable indicator must never delay startup.
            OpenMainWindow<LoginWindow>();
            CloseStartupProgress();

            // Start the indicator on a thread-pool thread. The agent bounds its own connect attempts and keeps
            // retrying in the background; its status stays visible (Offline/Faulted) through the indicator state store.
            // The task is fully guarded so a failure can never surface as an unobserved task exception.
            _ = Task.Run(async () =>
            {
                try
                {
                    await indicatorAgent.StartAsync();
                }
                catch (Exception ex)
                {
                    await LogUnhandledAsync(
                        ex,
                        "Indicator startup failed",
                        "IndicatorAgent.Start",
                        new ExceptionLogContext { MethodName = "IndicatorAgent.StartAsync" });
                }
            });
        }
        catch (Exception ex)
        {
            HideStartupProgress();
            await LogUnhandledAsync(ex, "Startup Error", "App Startup");

            MessageBox.Show(
                "TruckMate could not start. The error was logged. Please contact the system administrator.",
                "TruckMate Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown();
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_host is not null)
            {
                var indicatorAgent = _host.Services.GetService<IIndicatorAgent>();
                if (indicatorAgent is not null)
                {
                    await indicatorAgent.StopAsync();
                }

                using var shutdownCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await _host.StopAsync(shutdownCts.Token);
                _host.Dispose();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
        finally
        {
            _host = null;
            ReleaseSingleInstance();
        }

        base.OnExit(e);
    }

    private bool TryAcquireSingleInstance()
    {
        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);

        if (createdNew)
            return true;

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
        return false;
    }

    private void ReleaseSingleInstance()
    {
        if (_singleInstanceMutex is null)
            return;

        try
        {
            _singleInstanceMutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        finally
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
    }

    private static bool TryEnsureProgramDataDirectories(out string? errorMessage)
    {
        try
        {
            TruckMate.Infrastructure.System.TruckMateRuntimePaths.EnsureDirectories();
            errorMessage = null;
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            Trace.TraceError(ex.ToString());
            errorMessage = "TruckMate could not create its local data folders. Please run the installer as administrator or contact support.";
            return false;
        }
        catch (IOException ex)
        {
            Trace.TraceError(ex.ToString());
            errorMessage = $"TruckMate could not access its local data folders. Please make sure {TruckMate.Infrastructure.System.TruckMateRuntimePaths.RootDirectory} is available and contact support.";
            return false;
        }
    }

    public TWindow CreateWindow<TWindow>() where TWindow : Window
    {
        if (_host is null)
            throw new InvalidOperationException("Host not initialized.");

        var scope = _host.Services.CreateScope();
        try
        {
            var window = scope.ServiceProvider.GetRequiredService<TWindow>();
            window.Closed += (_, __) => scope.Dispose();
            return window;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public TWindow OpenWindow<TWindow>() where TWindow : Window
    {
        var window = CreateWindow<TWindow>();
        window.Show();
        return window;
    }

    private void ShowStartupProgress()
    {
        try
        {
            _startupProgress = new StartupProgressWindow();
            _startupProgress.Show();
        }
        catch (Exception ex)
        {
            _startupProgress = null;
            Trace.TraceWarning("Start-up progress window could not be shown: " + ex.Message);
        }
    }

    private void HideStartupProgress()
    {
        try
        {
            _startupProgress?.Hide();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Start-up progress window could not be hidden: " + ex.Message);
        }
    }

    private void CloseStartupProgress()
    {
        try
        {
            var window = _startupProgress;
            _startupProgress = null;
            window?.Close();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Start-up progress window could not be closed: " + ex.Message);
        }
    }


    public TWindow OpenMainWindow<TWindow>() where TWindow : Window
    {
        var window = OpenWindow<TWindow>();
        MainWindow = window;
        return window;
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnCurrentDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnTaskSchedulerUnobservedTaskException;

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnCurrentDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnTaskSchedulerUnobservedTaskException;
    }

    private async void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Mark recoverable UI exceptions handled before the first await; otherwise
        // the dispatcher can finish raising the event while this async handler is suspended.
        var canContinue = e.Exception is not OutOfMemoryException
            and not StackOverflowException
            and not AccessViolationException;
        if (canContinue)
            e.Handled = true;

        await LogUnhandledAsync(
            e.Exception,
            "Unhandled UI exception",
            "WPF Dispatcher",
            new ExceptionLogContext { MethodName = e.Exception.TargetSite?.Name });
        if (canContinue)
        {
            MessageBox.Show(
                "An unexpected error occurred. The error was logged and the application will remain open.",
                "Unexpected Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnCurrentDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            try
            {
                Task.Run(() => LogUnhandledAsync(
                        ex,
                        "Fatal application exception",
                        "AppDomain",
                        new ExceptionLogContext { MethodName = ex.TargetSite?.Name }))
                    .Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
            }
        }

        MessageBox.Show(
            "A fatal application error occurred. The error was logged. Please restart TruckMate.",
            "Fatal Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private async void OnTaskSchedulerUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();

        await LogUnhandledAsync(
            e.Exception,
            "Unobserved background task exception",
            "TaskScheduler",
            new ExceptionLogContext { MethodName = nameof(OnTaskSchedulerUnobservedTaskException) });
        MessageBox.Show(
            "A background operation failed. The error was logged and the application will remain open.",
            "Background Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private async Task LogUnhandledAsync(
        Exception exception,
        string title,
        string source,
        ExceptionLogContext? context = null)
    {
        try
        {
            if (_host is null)
                return;

            var handler = _host.Services.GetRequiredService<GlobalExceptionHandler>();
            await handler.HandleAsync(exception, title, source, context);
        }
        catch
        {
            // Last-resort guard: the global exception path must never crash the UI.
        }
    }

    private async Task<DatabaseInitializationResult> TryInitializeDatabaseAsync(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        var databaseInfo = GetSafeDatabaseInfo(connectionString);
        var isLocalDb = LocalDbTarget.IsLocalDb(connectionString);
        bool? databaseExists = null;
        var stage = DatabaseStartupStage.Probe;

        await WriteStartupLogAsync(
            $"Startup.DatabaseTarget Server={databaseInfo.Server}; Database={databaseInfo.Database}; MdfPath={databaseInfo.MdfPath}");

        try
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

            var connectionBuilder = new SqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(connectionBuilder.DataSource))
                throw new InvalidOperationException("Connection string 'DefaultConnection' does not specify a SQL Server instance.");

            if (string.IsNullOrWhiteSpace(connectionBuilder.InitialCatalog))
                throw new InvalidOperationException("Connection string 'DefaultConnection' does not specify a database name.");

            if (isLocalDb)
            {
                // LocalDB: check the instance, then create the MDF/LDF explicitly (or re-attach existing files) BEFORE EF Core
                // migrations run. Never relies on the connection string to create files and never creates a second empty database.
                using var provisionScope = scopeFactory.CreateScope();
                var provisioner = provisionScope.ServiceProvider.GetRequiredService<LocalDbDatabaseProvisioner>();
                var provisioned = await provisioner.EnsureDatabaseAsync(connectionString, cancellationToken);
                await WriteStartupLogAsync(
                    $"Startup.LocalDb Instance={provisioned.InstanceName}; Outcome={provisioned.Outcome}; " +
                    $"DataFile={provisioned.DataFilePath}; LogFile={provisioned.LogFilePath}");

                // A database created a moment ago is a new database for the planner: no backup, migrations build the schema.
                databaseExists = provisioned.Outcome != LocalDbProvisionOutcome.Created;
            }
            else
            {
                EnsureAttachedDatabaseDirectory(connectionBuilder.AttachDBFilename);

                // Connects to master first. If SQL Server itself is not reachable this fails here, before anything is created.
                databaseExists = await DatabaseExistsAsync(connectionString, cancellationToken);
            }
            await WriteStartupLogAsync(
                $"Startup.DatabaseExists Value={databaseExists.Value}; Mode={(databaseExists.Value ? "ExistingDatabase" : "NewDatabase")}");

            using (var migrationScope = scopeFactory.CreateScope())
            {
                var dbContext = migrationScope.ServiceProvider.GetRequiredService<TruckMateDbContext>();
                var pendingMigrations = databaseExists.Value
                    ? (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).ToArray()
                    : dbContext.Database.GetMigrations().ToArray();

                await WriteStartupLogAsync(
                    pendingMigrations.Length == 0
                        ? "Startup.Migrations.Pending Count=0"
                        : $"Startup.Migrations.Pending Count={pendingMigrations.Length}; Names={string.Join(",", pendingMigrations)}");

                var plan = DatabaseStartupPlanner.Plan(databaseExists.Value, pendingMigrations.Length);
                await WriteStartupLogAsync(
                    $"Startup.Plan Action={plan.Action}; RequiresBackup={plan.RequiresBackup}; ApplyMigrations={plan.ApplyMigrations}");

                if (plan.Action == DatabaseStartupAction.CreateDatabaseWithMigrations)
                {
                    await WriteStartupLogAsync("Startup.DatabaseCreate New database will be created by EF Core migrations (no backup: nothing exists yet).");
                }

                if (plan.RequiresBackup)
                {
                    stage = DatabaseStartupStage.Backup;
                    DatabaseBackupResult backup;
                    try
                    {
                        var backupService = migrationScope.ServiceProvider.GetRequiredService<IDatabaseBackupService>();
                        backup = await backupService.BackupBeforeMigrationAsync(
                            connectionString,
                            $"Pending migrations: {string.Join(",", pendingMigrations)}",
                            cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        throw new MigrationBackupException(
                            "The required pre-migration database backup failed.",
                            ex);
                    }

                    await WriteStartupLogAsync(
                        $"Startup.DatabaseBackup Created={backup.BackupCreated}; Path={backup.BackupPath}; Message={backup.Message}");

                    if (!backup.BackupCreated)
                    {
                        throw new MigrationBackupException(
                            $"The database backup service did not create the required backup. {backup.Message}");
                    }
                }

                if (plan.ApplyMigrations)
                {
                    stage = DatabaseStartupStage.Migrate;
                    await WriteStartupLogAsync("Startup.Migrations.Apply Started");
                    await dbContext.Database.MigrateAsync(cancellationToken);
                    await WriteStartupLogAsync("Startup.Migrations.Apply Completed");
                }
            }

            // Seed runs only after a successful migration. Every step re-checks before inserting (idempotent).
            stage = DatabaseStartupStage.Seed;
            await WriteStartupLogAsync("Startup.Seed Started");
            using (var seedScope = scopeFactory.CreateScope())
            {
                var validator = seedScope.ServiceProvider.GetRequiredService<SettingsStartupValidationService>();
                var validationResult = await validator.ValidateAndRepairAsync(cancellationToken);
                if (!validationResult.IsSuccess)
                {
                    throw new InvalidOperationException(
                        validationResult.Error ?? "Startup settings validation failed.");
                }

                await WriteStartupLogAsync(
                    validationResult.Warnings.Count == 0
                        ? "Startup.Seed Completed Nothing to seed."
                        : $"Startup.Seed Completed {string.Join(" ", validationResult.Warnings)}");
            }

            // A saved ERP Gate Pass configuration from an older release is brought up to the current mapping schema (only values
            // that still hold an old default change; customer-edited values are kept). Never blocks start-up.
            try
            {
                using var erpScope = scopeFactory.CreateScope();
                var upgraded = await erpScope.ServiceProvider.GetRequiredService<GatePassSettingsService>()
                    .UpgradeStoredConfigurationAsync(cancellationToken);
                if (upgraded.Count > 0)
                    await WriteStartupLogAsync("Startup.ErpConfigUpgraded " + string.Join(" | ", upgraded));
            }
            catch (Exception upgradeException) when (upgradeException is not OperationCanceledException)
            {
                await WriteStartupLogAsync("Startup.ErpConfigUpgradeSkipped " + upgradeException.GetType().Name);
            }

            // Read-only readiness check: reports what is missing, never repairs or deletes.
            stage = DatabaseStartupStage.Validate;
            await WriteStartupLogAsync("Startup.Validation Started");
            using (var readinessScope = scopeFactory.CreateScope())
            {
                var readiness = readinessScope.ServiceProvider.GetRequiredService<StartupReadinessService>();
                var superAdminSettings = readinessScope.ServiceProvider.GetRequiredService<SuperAdminSettings>();
                var problems = await readiness.CheckAsync(superAdminSettings, cancellationToken);
                if (problems.Count > 0)
                    throw new StartupReadinessException(problems);
            }

            await WriteStartupLogAsync("Startup.Validation Passed");
            return DatabaseInitializationResult.Success();
        }
        catch (Exception ex)
        {
            var kind = DatabaseStartupFailureClassifier.Classify(stage, databaseExists, ex);
            await WriteStartupLogAsync(
                $"Startup.DatabaseInitializationFailed Stage={stage}; Kind={kind}" + Environment.NewLine +
                GetSafeDatabaseExceptionDetails(ex));

            await LogUnhandledAsync(
                ex,
                kind == DatabaseStartupFailureKind.ServerUnavailable
                    ? "Startup.DatabaseUnavailable"
                    : "Startup.DatabaseInitializationFailed",
                "Database initialization",
                new ExceptionLogContext { MethodName = nameof(TryInitializeDatabaseAsync) }
                    .Add("Server", databaseInfo.Server)
                    .Add("Database", databaseInfo.Database)
                    .Add("DatabaseExists", databaseExists?.ToString() ?? "<unknown>")
                    .Add("Stage", stage.ToString())
                    .Add("FailureKind", kind.ToString())
                    .Add("MdfPath", databaseInfo.MdfPath));

            return DatabaseInitializationResult.Failure(
                GetDatabaseStartupErrorMessage(ex, kind, isLocalDb, databaseInfo));
        }
    }

    private static async Task<bool> DatabaseExistsAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

        var targetBuilder = new SqlConnectionStringBuilder(connectionString);
        var databaseName = targetBuilder.InitialCatalog;

        if (string.IsNullOrWhiteSpace(databaseName))
            throw new InvalidOperationException("Connection string 'DefaultConnection' does not specify a database name.");

        if (databaseName.Length > 128)
            throw new InvalidOperationException("The configured database name exceeds the SQL Server identifier length limit.");

        var masterBuilder = new SqlConnectionStringBuilder(targetBuilder.ConnectionString)
        {
            InitialCatalog = "master"
        };

        await using var connection = new SqlConnection(masterBuilder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CASE
                WHEN DB_ID(@databaseName) IS NULL THEN 0
                ELSE 1
            END;
            """;
        command.Parameters.Add("@databaseName", System.Data.SqlDbType.NVarChar, 128).Value = databaseName;

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int exists
            ? exists == 1
            : throw new InvalidOperationException("SQL Server returned an unexpected database existence result.");
    }

    private static string GetDatabaseStartupErrorMessage(
        Exception exception,
        DatabaseStartupFailureKind kind,
        bool isLocalDb,
        (string Server, string Database, string MdfPath) databaseInfo)
    {
        if (FindException<LocalDbException>(exception) is { } localDbException)
            return localDbException.Message;

        var message = DatabaseStartupMessages.For(kind, databaseInfo.Server, databaseInfo.Database);

        if (exception is StartupReadinessException readinessException)
        {
            message += Environment.NewLine + Environment.NewLine +
                string.Join(Environment.NewLine, readinessException.Problems.Select(problem => "- " + problem));
        }

        return message;
    }

    private static TException? FindException<TException>(Exception exception)
        where TException : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException match)
                return match;
        }

        return null;
    }


    private static bool ContainsException<TException>(Exception exception)
        where TException : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException)
                return true;
        }

        return false;
    }

    private static string GetSafeDatabaseExceptionDetails(Exception exception)
    {
        var details = new StringBuilder();

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (details.Length > 0)
                details.AppendLine();

            details.Append(current.GetType().Name).Append(": ").Append(current.Message);
            if (current is SqlException sqlException)
            {
                var errorNumbers = sqlException.Errors
                    .Cast<SqlError>()
                    .Select(error => error.Number)
                    .Distinct();
                details.Append(" SQL error numbers: ").Append(string.Join(",", errorNumbers));
            }
        }

        return details.ToString();
    }

    private static (string Server, string Database, string MdfPath) GetSafeDatabaseInfo(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return ("<missing>", "<missing>", "<missing>");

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

    private static void EnsureAttachedDatabaseDirectory(string? mdfPath)
    {
        if (string.IsNullOrWhiteSpace(mdfPath))
            return;

        var mdfDirectory = Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(mdfPath));
        if (string.IsNullOrWhiteSpace(mdfDirectory))
            throw new InvalidOperationException("The configured AttachDBFilename directory is invalid.");

        Directory.CreateDirectory(mdfDirectory);
        EnsureDirectoryWritable(mdfDirectory);
    }

    private static void EnsureDirectoryWritable(string directory)
    {
        var probePath = Path.Combine(directory, $".truckmate-db-write-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(probePath, "ok");
        File.Delete(probePath);
    }

    // Earlier TruckMate test builds stored data under C:\\ProgramData\\TruckMate. Nothing is moved automatically: PDF paths
    // stored in the database are absolute, so an existing installation must be migrated deliberately (see release notes).
    private static async Task LogLegacyDataFolderNoticeAsync()
    {
        try
        {
            var legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "TruckMate");
            if (Directory.Exists(legacy))
            {
                await WriteStartupLogAsync(
                    $"Startup.LegacyDataFolder Detected Path={legacy}. Not used and not moved. If this PC is an UPGRADE of an earlier " +
                    "TruckMate install, its stored PDF paths and old logs/backups must be migrated manually.");
            }
        }
        catch
        {
            // Advisory only.
        }
    }

    private static async Task WriteStartupLogAsync(string message)
    {
        try
        {
            var directory = TruckMate.Infrastructure.System.TruckMateRuntimePaths.LogDirectory;
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"startup-{DateTime.UtcNow:yyyyMMdd}.log");
            var content = new StringBuilder()
                .AppendLine("------------------------------------------------------------")
                .AppendLine($"UTC: {DateTime.UtcNow:O}")
                .AppendLine(message)
                .ToString();

            await File.AppendAllTextAsync(path, content);
        }
        catch
        {
            System.Diagnostics.Trace.TraceError(message);
        }
    }

    private sealed class StartupReadinessException : Exception
    {
        public StartupReadinessException(IReadOnlyList<string> problems)
            : base("Startup readiness check failed: " + string.Join(" | ", problems))
        {
            Problems = problems;
        }

        public IReadOnlyList<string> Problems { get; }
    }

    private sealed class MigrationBackupException : Exception
    {
        public MigrationBackupException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }

    private sealed record DatabaseInitializationResult(bool Succeeded, string UserMessage)
    {
        public static DatabaseInitializationResult Success() => new(true, string.Empty);

        public static DatabaseInitializationResult Failure(string userMessage) => new(false, userMessage);
    }

    private static void RegisterPresentation(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<CurrentSessionService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<ErpQueueAttentionMonitor>();
        services.AddSingleton<GlobalExceptionHandler>();

        var superAdminSettings = configuration
            .GetSection("SuperAdmin")
            .Get<SuperAdminSettings>() ?? new SuperAdminSettings();

        services.AddSingleton(superAdminSettings);
        services.AddTransient<ISuperAdminAuthenticationService, SuperAdminAuthenticationService>();

        services.AddTransient<LoginViewModel>();
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<FirstWeightViewModel>();
        services.AddTransient<SecondWeightViewModel>();

        services.AddTransient<AdminWindowViewModel>();
        services.AddTransient<AdminDashboardViewModel>();
        services.AddTransient<AdminOperatorsViewModel>();
        services.AddTransient<AdminSupplierViewModel>();
        services.AddTransient<AdminMaterialViewModel>();
        services.AddTransient<AdminBagManagementViewModel>();
        services.AddTransient<ErpMasterDataSyncViewModel>();
        services.AddTransient<ErpSyncMonitorViewModel>();
        services.AddTransient<AdminTransporterViewModel>();
        services.AddTransient<AdminVehicleViewModel>();
        services.AddTransient<AdminTransactionsViewModel>();
        services.AddTransient<AdminReportsViewModel>();
        services.AddTransient<AdminPdfTicketsViewModel>();
        services.AddTransient<AdminPrinterSettingsViewModel>();
        services.AddTransient<AdminAnprProtectionViewModel>();

        services.AddTransient<SuperAdminWindowViewModel>();
        services.AddTransient<SuperAdminDashboardViewModel>();
        services.AddTransient<UserManagementViewModel>();
        services.AddTransient<SuperAdminSupplierViewModel>();
        services.AddTransient<SuperAdminMaterialViewModel>();
        services.AddTransient<SuperAdminBagManagementViewModel>();
        services.AddTransient<SuperAdminErpIntegrationViewModel>();
        services.AddTransient<SuperAdminGatePassErpViewModel>();
        services.AddTransient<SuperAdminSettingsViewModel>();
        services.AddTransient<AnprCameraSettingsViewModel>();
        services.AddTransient<TrafficLightSettingsViewModel>();
        services.AddTransient<SuperAdminAuditViewModel>();
        services.AddTransient<SuperAdminLicenseViewModel>();
        services.AddTransient<SystemErrorReportsViewModel>();
        services.AddTransient<BugReportsViewModel>();

        services.AddTransient<AuditWindowViewModel>();

        services.AddTransient<OperatorViewModel>();
        services.AddTransient<OperatorErpQueueViewModel>();
        services.AddTransient<OperatorTransactionsViewModel>();
        services.AddTransient<OperatorReprintViewModel>();
        services.AddTransient<OperatorReportsViewModel>();
        services.AddTransient<OperationPageViewModel>();

        services.AddTransient<LoginWindow>();
        services.AddTransient<MainWindow>();
        services.AddTransient<AdminWindow>();
        services.AddTransient<OperatorWindow>();
        services.AddTransient<SuperAdminWindow>();
        services.AddTransient<AuditWindow>();
        services.AddTransient<FirstWeightWindow>();
        services.AddTransient<SecondWeightWindow>();

        services.AddTransient<DashboardView>();
        services.AddTransient<FirstWeightView>();
        services.AddTransient<SecondWeightView>();

        services.AddTransient<AdminDashboardView>();
        services.AddTransient<AdminOperatorsView>();
        services.AddTransient<AdminSupplierView>();
        services.AddTransient<AdminMaterialView>();
        services.AddTransient<AdminBagManagementView>();
        services.AddTransient<ErpMasterDataSyncView>();
        services.AddTransient<ErpSyncMonitorView>();
        services.AddTransient<OperatorErpQueuePage>();
        services.AddTransient<AdminTransporterView>();
        services.AddTransient<AdminVehicleView>();
        services.AddTransient<AdminTransactionsView>();
        services.AddTransient<AdminReportsView>();
        services.AddTransient<AdminPdfTicketsView>();
        services.AddTransient<AdminPrinterSettingsView>();
        services.AddTransient<AdminAnprProtectionView>();

        services.AddTransient<SuperAdminDashboardView>();
        services.AddTransient<UserManagementView>();
        services.AddTransient<SuperAdminSupplierView>();
        services.AddTransient<SuperAdminMaterialView>();
        services.AddTransient<SuperAdminBagManagementView>();
        services.AddTransient<SuperAdminErpIntegrationView>();
        services.AddTransient<SuperAdminGatePassErpView>();
        services.AddTransient<SuperAdminSettingsView>();
        services.AddTransient<SuperAdminAuditView>();
        services.AddTransient<SuperAdminLicenseView>();
        services.AddTransient<SystemErrorReportsView>();
        services.AddTransient<BugReportsView>();

        services.AddTransient<TransactionsPage>();
        services.AddTransient<ReprintPage>();
        services.AddTransient<PdfTicketsPage>();
        services.AddTransient<ReportsPage>();
        services.AddTransient<OperationPage>();

        services.AddTransient<Func<LoginWindow>>(_ => CreateWindowFactory<LoginWindow>());
        services.AddTransient<Func<SuperAdminWindow>>(_ => CreateWindowFactory<SuperAdminWindow>());
        services.AddTransient<Func<AdminWindow>>(_ => CreateWindowFactory<AdminWindow>());
        services.AddTransient<Func<AuditWindow>>(_ => CreateWindowFactory<AuditWindow>());
        services.AddTransient<Func<OperatorWindow>>(_ => CreateWindowFactory<OperatorWindow>());
        services.AddTransient<Func<FirstWeightWindow>>(_ => CreateWindowFactory<FirstWeightWindow>());
        services.AddTransient<Func<SecondWeightWindow>>(_ => CreateWindowFactory<SecondWeightWindow>());

        services.AddTransient<Func<DashboardView>>(_ => CreateElementFactory<DashboardView>());
        services.AddTransient<Func<FirstWeightView>>(_ => CreateElementFactory<FirstWeightView>());
        services.AddTransient<Func<SecondWeightView>>(_ => CreateElementFactory<SecondWeightView>());

        services.AddTransient<Func<AdminDashboardView>>(_ => CreateElementFactory<AdminDashboardView>());
        services.AddTransient<Func<AdminOperatorsView>>(_ => CreateElementFactory<AdminOperatorsView>());
        services.AddTransient<Func<AdminSupplierView>>(_ => CreateElementFactory<AdminSupplierView>());
        services.AddTransient<Func<AdminMaterialView>>(_ => CreateElementFactory<AdminMaterialView>());
        services.AddTransient<Func<AdminBagManagementView>>(_ => CreateElementFactory<AdminBagManagementView>());
        services.AddTransient<Func<ErpMasterDataSyncView>>(_ => CreateElementFactory<ErpMasterDataSyncView>());
        services.AddTransient<Func<ErpSyncMonitorView>>(_ => CreateElementFactory<ErpSyncMonitorView>());
        services.AddTransient<Func<AdminTransporterView>>(_ => CreateElementFactory<AdminTransporterView>());
        services.AddTransient<Func<AdminVehicleView>>(_ => CreateElementFactory<AdminVehicleView>());
        services.AddTransient<Func<AdminTransactionsView>>(_ => CreateElementFactory<AdminTransactionsView>());
        services.AddTransient<Func<AdminReportsView>>(_ => CreateElementFactory<AdminReportsView>());
        services.AddTransient<Func<AdminPdfTicketsView>>(_ => CreateElementFactory<AdminPdfTicketsView>());
        services.AddTransient<Func<AdminPrinterSettingsView>>(_ => CreateElementFactory<AdminPrinterSettingsView>());
        services.AddTransient<Func<AdminAnprProtectionView>>(_ => CreateElementFactory<AdminAnprProtectionView>());

        services.AddTransient<Func<SuperAdminDashboardView>>(_ => CreateElementFactory<SuperAdminDashboardView>());
        services.AddTransient<Func<UserManagementView>>(_ => CreateElementFactory<UserManagementView>());
        services.AddTransient<Func<SuperAdminSupplierView>>(_ => CreateElementFactory<SuperAdminSupplierView>());
        services.AddTransient<Func<SuperAdminMaterialView>>(_ => CreateElementFactory<SuperAdminMaterialView>());
        services.AddTransient<Func<SuperAdminBagManagementView>>(_ => CreateElementFactory<SuperAdminBagManagementView>());
        services.AddTransient<Func<SuperAdminErpIntegrationView>>(_ => CreateElementFactory<SuperAdminErpIntegrationView>());
        services.AddTransient<Func<SuperAdminGatePassErpView>>(_ => CreateElementFactory<SuperAdminGatePassErpView>());
        services.AddTransient<Func<SuperAdminSettingsView>>(_ => CreateElementFactory<SuperAdminSettingsView>());
        services.AddTransient<Func<SuperAdminAuditView>>(_ => CreateElementFactory<SuperAdminAuditView>());
        services.AddTransient<Func<SuperAdminLicenseView>>(_ => CreateElementFactory<SuperAdminLicenseView>());
        services.AddTransient<Func<SystemErrorReportsView>>(_ => CreateElementFactory<SystemErrorReportsView>());
        services.AddTransient<Func<BugReportsView>>(_ => CreateElementFactory<BugReportsView>());


        services.AddTransient<CompanyProfileViewModel>();
        services.AddTransient<CompanyProfileView>();
        services.AddTransient<Func<CompanyProfileView>>(_ => CreateElementFactory<CompanyProfileView>());


        services.AddScoped<IPrintService, WpfPrintService>();
        services.AddTransient<OperatorPdfTicketsViewModel>();
        services.AddTransient<Func<PdfTicketsPage>>(_ => CreateElementFactory<PdfTicketsPage>());

        // Operator pages: one short-lived scope (and DbContext) per page visit, disposed when the page is left.
        services.AddTransient<Func<TransactionsPage>>(_ => CreateElementFactory<TransactionsPage>());
        services.AddTransient<Func<ReprintPage>>(_ => CreateElementFactory<ReprintPage>());
        services.AddTransient<Func<ReportsPage>>(_ => CreateElementFactory<ReportsPage>());
        services.AddTransient<Func<OperatorErpQueuePage>>(_ => CreateElementFactory<OperatorErpQueuePage>());

        services.AddTransient<OperatorReprintViewModel>();
    }
    

    private static Func<TWindow> CreateWindowFactory<TWindow>() where TWindow : Window
    {
        return () => GetCurrentApp().CreateWindow<TWindow>();
    }

    private static Func<TElement> CreateElementFactory<TElement>() where TElement : FrameworkElement
    {
        return () => GetCurrentApp().CreateElement<TElement>();
    }

    private TElement CreateElement<TElement>() where TElement : FrameworkElement
    {
        if (_host is null)
            throw new InvalidOperationException("Host not initialized.");

        var scope = _host.Services.CreateScope();
        try
        {
            var element = scope.ServiceProvider.GetRequiredService<TElement>();
            element.Unloaded += DisposeScopeOnUnload;
            return element;

            void DisposeScopeOnUnload(object sender, RoutedEventArgs args)
            {
                element.Unloaded -= DisposeScopeOnUnload;
                scope.Dispose();
            }
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    private static App GetCurrentApp()
    {
        return Current as App
            ?? throw new InvalidOperationException("The WPF application is not available.");
    }

}
