using System.Collections.ObjectModel;
using System.Threading;
using System.Windows;
using TruckMate.Application.Abstractions.Files;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Reports.Services;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminReportsViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly ReportsService _reportsService;
    private readonly TransactionApplicationService _transactionService;
    private readonly UserManagementService _userManagementService;
    private readonly CompanyProfileService _companyProfileService;
    private readonly IPdfGenerator _pdfGenerator;
    private readonly IFileStorage _fileStorage;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private readonly SemaphoreSlim _searchLock = new(1, 1);

    private DateTime? _fromDate;
    private DateTime? _toDate;
    private string _vehicleNumber = string.Empty;
    private TransactionReportType _selectedReportType = TransactionReportType.AllTransactions;
    private TransactionStatus? _selectedStatus;
    private DirectionType? _selectedDirectionType;
    private DirectionOptionDto? _selectedDirectionOption;
    private LookupItemDto? _selectedSupplier;
    private LookupItemDto? _selectedMaterial;
    private LookupItemDto? _selectedTransporter;
    private LookupItemDto? _selectedOperator;
    private bool _isBusy;
    private bool _isInitialized;
    private int _totalRecords;
    private int _pendingCount;
    private int _completedCount;
    private int _cancelledCount;
    private decimal _totalNetWeight;
    private decimal _totalScaleNetWeight;
    private decimal _totalBagDeduction;
    private decimal _totalFinalNetWeight;

    public AdminReportsViewModel(
        ReportsService reportsService,
        TransactionApplicationService transactionService,
        UserManagementService userManagementService,
        CompanyProfileService companyProfileService,
        IPdfGenerator pdfGenerator,
        IFileStorage fileStorage,
        IExceptionLogger exceptionLogger)
    {
        _reportsService = reportsService ?? throw new ArgumentNullException(nameof(reportsService));
        _transactionService = transactionService ?? throw new ArgumentNullException(nameof(transactionService));
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        _companyProfileService = companyProfileService ?? throw new ArgumentNullException(nameof(companyProfileService));
        _pdfGenerator = pdfGenerator ?? throw new ArgumentNullException(nameof(pdfGenerator));
        _fileStorage = fileStorage ?? throw new ArgumentNullException(nameof(fileStorage));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        SearchCommand = new AsyncRelayCommand(SearchAsync, CanSearch);
        ClearCommand = new RelayCommand(Clear, CanClear);
        ExportPdfCommand = new AsyncRelayCommand(ExportPdfAsync, () => !IsBusy);
    }

    public ObservableCollection<WeighTransactionDto> Items { get; } = new();
    public ObservableCollection<TransactionReportType> ReportTypes { get; } = new(Enum.GetValues<TransactionReportType>());
    public ObservableCollection<TransactionStatus> StatusList { get; } = new(Enum.GetValues<TransactionStatus>());
    public ObservableCollection<DirectionType> DirectionTypes { get; } = new(Enum.GetValues<DirectionType>());
    public ObservableCollection<LookupItemDto> Suppliers { get; } = new();
    public ObservableCollection<LookupItemDto> Materials { get; } = new();
    public ObservableCollection<LookupItemDto> Transporters { get; } = new();
    public ObservableCollection<LookupItemDto> Operators { get; } = new();
    public ObservableCollection<DirectionOptionDto> AllDirectionOptions { get; } = new();
    public ObservableCollection<DirectionOptionDto> FilteredDirectionOptions { get; } = new();

    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand ClearCommand { get; }
    public AsyncRelayCommand ExportPdfCommand { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _initializeLock.WaitAsync(cancellationToken);

        try
        {
            if (_isInitialized)
                return;

            IsBusy = true;
            await LoadLookupsAsync(cancellationToken);
            await LoadDirectionOptionsAsync(cancellationToken);
            FromDate ??= DateTime.Today;
            ToDate ??= DateTime.Today;
            await SearchAsync(cancellationToken);
            _isInitialized = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Admin report initialize failed",
                nameof(InitializeAsync),
                BuildLogContext(nameof(InitializeAsync)));

            if (!IsDisposed)
                MessageBox.Show("Report filters failed to load. The error was logged.", "Admin Reports");
        }
        finally
        {
            IsBusy = false;
            _initializeLock.Release();
        }
    }

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public string VehicleNumber
    {
        get => _vehicleNumber;
        set => SetProperty(ref _vehicleNumber, value);
    }

    public TransactionReportType SelectedReportType
    {
        get => _selectedReportType;
        set => SetProperty(ref _selectedReportType, value);
    }

    public TransactionStatus? SelectedStatus
    {
        get => _selectedStatus;
        set => SetProperty(ref _selectedStatus, value);
    }

    public DirectionType? SelectedDirectionType
    {
        get => _selectedDirectionType;
        set
        {
            if (SetProperty(ref _selectedDirectionType, value))
                FilterDirectionOptions();
        }
    }

    public DirectionOptionDto? SelectedDirectionOption
    {
        get => _selectedDirectionOption;
        set => SetProperty(ref _selectedDirectionOption, value);
    }

    public LookupItemDto? SelectedSupplier
    {
        get => _selectedSupplier;
        set => SetProperty(ref _selectedSupplier, value);
    }

    public LookupItemDto? SelectedMaterial
    {
        get => _selectedMaterial;
        set => SetProperty(ref _selectedMaterial, value);
    }

    public LookupItemDto? SelectedTransporter
    {
        get => _selectedTransporter;
        set => SetProperty(ref _selectedTransporter, value);
    }

    public LookupItemDto? SelectedOperator
    {
        get => _selectedOperator;
        set => SetProperty(ref _selectedOperator, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchCommand.RaiseCanExecuteChanged();
                ClearCommand.RaiseCanExecuteChanged();
                ExportPdfCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int TotalRecords
    {
        get => _totalRecords;
        set => SetProperty(ref _totalRecords, value);
    }

    public int PendingCount
    {
        get => _pendingCount;
        set => SetProperty(ref _pendingCount, value);
    }

    public int CompletedCount
    {
        get => _completedCount;
        set => SetProperty(ref _completedCount, value);
    }

    public int CancelledCount
    {
        get => _cancelledCount;
        set => SetProperty(ref _cancelledCount, value);
    }

    public decimal TotalNetWeight
    {
        get => _totalNetWeight;
        set => SetProperty(ref _totalNetWeight, value);
    }

    public decimal TotalScaleNetWeight
    {
        get => _totalScaleNetWeight;
        set => SetProperty(ref _totalScaleNetWeight, value);
    }

    public decimal TotalBagDeduction
    {
        get => _totalBagDeduction;
        set => SetProperty(ref _totalBagDeduction, value);
    }

    public decimal TotalFinalNetWeight
    {
        get => _totalFinalNetWeight;
        set => SetProperty(ref _totalFinalNetWeight, value);
    }

    private bool CanSearch() => !IsBusy;
    private bool CanClear() => !IsBusy;

    private async Task LoadLookupsAsync(CancellationToken cancellationToken)
    {
        Suppliers.Clear();
        Materials.Clear();
        Transporters.Clear();
        Operators.Clear();

        var suppliers = await _transactionService.GetActiveSuppliersAsync(cancellationToken);
        var materials = await _transactionService.GetActiveMaterialsAsync(cancellationToken);
        var transporters = await _transactionService.GetActiveTransportersAsync(cancellationToken);
        var usersResult = await _userManagementService.GetAllAsync(cancellationToken);

        foreach (var item in suppliers.OrderBy(x => x.Name))
            Suppliers.Add(item);

        foreach (var item in materials.OrderBy(x => x.Name))
            Materials.Add(item);

        foreach (var item in transporters.OrderBy(x => x.Name))
            Transporters.Add(item);

        if (usersResult.IsSuccess && usersResult.Value is not null)
        {
            foreach (var item in usersResult.Value
                         .Where(x => string.Equals(x.RoleName, "Operator", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(x => x.Username))
            {
                Operators.Add(new LookupItemDto(item.Id, item.Username));
            }
        }
    }

    private async Task LoadDirectionOptionsAsync(CancellationToken cancellationToken)
    {
        AllDirectionOptions.Clear();

        var options = await _transactionService.GetDirectionOptionsAsync(cancellationToken);

        foreach (var item in options.OrderBy(x => x.DirectionType).ThenBy(x => x.Id))
            AllDirectionOptions.Add(item);

        FilterDirectionOptions();
    }

    private void FilterDirectionOptions()
    {
        FilteredDirectionOptions.Clear();

        var options = AllDirectionOptions.AsEnumerable();

        if (SelectedDirectionType.HasValue)
            options = options.Where(x => x.DirectionType == SelectedDirectionType.Value);

        foreach (var item in options.OrderBy(x => x.DirectionType).ThenBy(x => x.Id))
            FilteredDirectionOptions.Add(item);

        if (SelectedDirectionOption is not null &&
            !FilteredDirectionOptions.Any(x => x.Id == SelectedDirectionOption.Id))
        {
            SelectedDirectionOption = null;
        }
    }

    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        if (!await _searchLock.WaitAsync(0, cancellationToken))
            return;

        try
        {
            IsBusy = true;
            var result = await GetReportForCurrentFiltersAsync(cancellationToken);
            ApplyResult(result);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Admin report search failed",
                nameof(SearchAsync),
                BuildLogContext(nameof(SearchAsync)));

            if (!IsDisposed)
                MessageBox.Show("Report search failed. The error was logged.", "Admin Reports");
        }
        finally
        {
            IsBusy = false;
            _searchLock.Release();
        }
    }

    private async Task ExportPdfAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;
            cancellationToken.ThrowIfCancellationRequested();

            var result = await GetReportForCurrentFiltersAsync(cancellationToken);
            ApplyResult(result);

            if (result.Items.Count == 0)
            {
                MessageBox.Show("No data to export.", "Admin Reports");
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PDF Files (*.pdf)|*.pdf",
                FileName = $"Report_{DateTime.Now:yyyyMMdd_HHmm}.pdf"
            };

            if (dialog.ShowDialog() != true)
                return;

            var model = new TransactionReportPdfModel
            {
                DocumentTitle = "Admin Transaction Report",
                DocumentNumber = $"ADM-{DateTime.Now:yyyyMMdd-HHmm}",
                LogoPath = await GetLogoPathAsync(cancellationToken),
                FilterSummary = BuildFilterSummary(),
                GeneratedOnLocal = DateTime.Now,
                Items = result.Items.ToList(),
                TotalRecords = result.TotalRecords,
                PendingCount = result.PendingCount,
                CompletedCount = result.CompletedCount,
                CancelledCount = result.CancelledCount,
                TotalNetWeight = result.TotalNetWeight,
                TotalScaleNetWeight = result.TotalScaleNetWeight,
                TotalBagDeduction = result.TotalBagDeduction,
                TotalFinalNetWeight = result.TotalFinalNetWeight
            };

            var pdfBytes = await _pdfGenerator.GenerateTransactionReportPdfAsync(model, cancellationToken);
            await _fileStorage.SaveFileAsync(dialog.FileName, pdfBytes, cancellationToken);

            if (!IsDisposed)
                MessageBox.Show("PDF exported successfully.", "Admin Reports");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Admin report export failed",
                nameof(ExportPdfAsync),
                BuildLogContext(nameof(ExportPdfAsync)));

            if (!IsDisposed)
                MessageBox.Show("PDF export failed. The error was logged.", "Export PDF Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<TransactionReportResultDto> GetReportForCurrentFiltersAsync(CancellationToken cancellationToken)
    {
        if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
        {
            MessageBox.Show("From Date cannot be greater than To Date.", "Admin Reports");
            return new TransactionReportResultDto();
        }

        return await _reportsService.GetTransactionReportAsync(BuildFilter(), cancellationToken);
    }

    private async Task<string?> GetLogoPathAsync(CancellationToken cancellationToken)
    {
        var profile = await _companyProfileService.GetAsync(cancellationToken);
        return profile?.LogoPath;
    }

    private TransactionReportFilter BuildFilter()
    {
        return new TransactionReportFilter
        {
            FromDateUtc = FromDate?.Date,
            ToDateUtc = ToDate?.Date.AddDays(1).AddTicks(-1),
            VehicleNumber = string.IsNullOrWhiteSpace(VehicleNumber)
                ? null
                : VehicleNumber.Trim().ToUpperInvariant(),
            SupplierId = SelectedSupplier?.Id,
            MaterialId = SelectedMaterial?.Id,
            TransporterId = SelectedTransporter?.Id,
            OperatorId = SelectedOperator?.Id,
            Status = SelectedStatus,
            DirectionType = SelectedDirectionType,
            DirectionOptionId = SelectedDirectionOption?.Id,
            ReportType = SelectedReportType
        };
    }

    private void ApplyResult(TransactionReportResultDto result)
    {
        TotalRecords = result.TotalRecords;
        PendingCount = result.PendingCount;
        CompletedCount = result.CompletedCount;
        CancelledCount = result.CancelledCount;
        TotalNetWeight = result.TotalNetWeight;
        TotalScaleNetWeight = result.TotalScaleNetWeight;
        TotalBagDeduction = result.TotalBagDeduction;
        TotalFinalNetWeight = result.TotalFinalNetWeight;

        Items.Clear();

        foreach (var item in result.Items)
            Items.Add(item);
    }

    private void Clear()
    {
        FromDate = null;
        ToDate = null;
        VehicleNumber = string.Empty;
        SelectedSupplier = null;
        SelectedMaterial = null;
        SelectedTransporter = null;
        SelectedOperator = null;
        SelectedStatus = null;
        SelectedDirectionType = null;
        SelectedDirectionOption = null;
        SelectedReportType = TransactionReportType.AllTransactions;

        TotalRecords = 0;
        PendingCount = 0;
        CompletedCount = 0;
        CancelledCount = 0;
        TotalNetWeight = 0;
        TotalScaleNetWeight = 0;
        TotalBagDeduction = 0;
        TotalFinalNetWeight = 0;

        Items.Clear();
        FilterDirectionOptions();
    }

    private string BuildFilterSummary()
    {
        var parts = new List<string>();

        if (FromDate.HasValue)
            parts.Add($"From {FromDate.Value:dd-MM-yyyy}");

        if (ToDate.HasValue)
            parts.Add($"To {ToDate.Value:dd-MM-yyyy}");

        if (!string.IsNullOrWhiteSpace(VehicleNumber))
            parts.Add($"Vehicle {VehicleNumber.Trim().ToUpperInvariant()}");

        if (SelectedSupplier is not null)
            parts.Add($"Supplier {SelectedSupplier.Name}");

        if (SelectedMaterial is not null)
            parts.Add($"Material {SelectedMaterial.Name}");

        if (SelectedTransporter is not null)
            parts.Add($"Transporter {SelectedTransporter.Name}");

        if (SelectedOperator is not null)
            parts.Add($"Operator {SelectedOperator.Name}");

        if (SelectedStatus.HasValue)
            parts.Add($"Status {SelectedStatus.Value}");

        if (SelectedDirectionType.HasValue)
            parts.Add($"Direction {SelectedDirectionType.Value.ToDisplayText()}");

        if (SelectedDirectionOption is not null)
            parts.Add($"Sub Type {SelectedDirectionOption.Name}");

        parts.Add($"Report Type {SelectedReportType}");

        return string.Join(", ", parts);
    }

    private ExceptionLogContext BuildLogContext(string methodName)
    {
        return new ExceptionLogContext
        {
            MethodName = methodName,
            VehicleNumber = VehicleNumber
        }
        .Add("ReportType", SelectedReportType)
        .Add("Status", SelectedStatus)
        .Add("DirectionType", SelectedDirectionType)
        .Add("DirectionOptionId", SelectedDirectionOption?.Id)
        .Add("SupplierId", SelectedSupplier?.Id)
        .Add("MaterialId", SelectedMaterial?.Id)
        .Add("TransporterId", SelectedTransporter?.Id)
        .Add("OperatorId", SelectedOperator?.Id)
        .Add("FromDate", FromDate)
        .Add("ToDate", ToDate);
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        SearchCommand.Cancel();
        ExportPdfCommand.Cancel();
        _initializeLock.Dispose();
        _searchLock.Dispose();

        base.Dispose();
    }
}
