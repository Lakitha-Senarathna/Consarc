using Microsoft.EntityFrameworkCore;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence;

public sealed class TruckMateDbContext : DbContext
{
    public TruckMateDbContext(DbContextOptions<TruckMateDbContext> options) : base(options)
    {
    }

    

    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();
    public DbSet<ServiceToggle> ServiceToggles => Set<ServiceToggle>();
    public DbSet<CameraSetting> CameraSettings => Set<CameraSetting>();
    public DbSet<IndicatorSetting> IndicatorSettings => Set<IndicatorSetting>();

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<User> Users => Set<User>();

    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<Bag> Bags => Set<Bag>();
    public DbSet<Transporter> Transporters => Set<Transporter>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<WeighTransaction> WeighTransactions => Set<WeighTransaction>();
    public DbSet<WeighTransactionBagDetail> WeighTransactionBagDetails => Set<WeighTransactionBagDetail>();
    public DbSet<WeighTransactionBagLine> WeighTransactionBagLines => Set<WeighTransactionBagLine>();
    public DbSet<TransactionRemark> TransactionRemarks => Set<TransactionRemark>();
    public DbSet<WeightSnapshot> WeightSnapshots => Set<WeightSnapshot>();
    public DbSet<PdfLog> PdfLogs => Set<PdfLog>();
    public DbSet<TicketPrintJob> TicketPrintJobs => Set<TicketPrintJob>();
    public DbSet<PdfGenerationJob> PdfGenerationJobs => Set<PdfGenerationJob>();

    public DbSet<HardwareLog> HardwareLogs => Set<HardwareLog>();
    public DbSet<AuditTrail> AuditTrails => Set<AuditTrail>();

    public DbSet<SystemLicense> SystemLicenses => Set<SystemLicense>();
    public DbSet<SuperAdminAccessState> SuperAdminAccessStates => Set<SuperAdminAccessState>();

    public DbSet<SystemErrorReport> SystemErrorReports => Set<SystemErrorReport>();

    public DbSet<BugReport> BugReports => Set<BugReport>();

    public DbSet<PrinterSetting> PrinterSettings => Set<PrinterSetting>();

    public DbSet<TransactionCounter> TransactionCounters => Set<TransactionCounter>();

    public DbSet<MobileSyncOutbox> MobileSyncOutbox => Set<MobileSyncOutbox>();
    public DbSet<ErpIntegrationProfile> ErpIntegrationProfiles => Set<ErpIntegrationProfile>();
    public DbSet<ErpSyncOutbox> ErpSyncOutbox => Set<ErpSyncOutbox>();
    public DbSet<ErpSyncAttemptHistory> ErpSyncAttemptHistories => Set<ErpSyncAttemptHistory>();
    public DbSet<ErpGatePassSettings> ErpGatePassSettings => Set<ErpGatePassSettings>();
    public DbSet<ErpMasterDataSyncRun> ErpMasterDataSyncRuns => Set<ErpMasterDataSyncRun>();
    public DbSet<ErpMasterDataSyncItem> ErpMasterDataSyncItems => Set<ErpMasterDataSyncItem>();

    public DbSet<DirectionOption> DirectionOptions => Set<DirectionOption>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TruckMateDbContext).Assembly);
        base.OnModelCreating(modelBuilder);


        
    }
}
