using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.MasterData.Services;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminSupplierViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly SupplierManagementService _supplierManagementService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private SupplierRow? _selectedSupplier;
    private string _code = string.Empty;
    private string _name = string.Empty;
    private string? _address;
    private string? _contact;
    private bool _isActive = true;
    private bool _isBusy;
    private bool _isInitialized;

    private bool _isModalOpen;
    private bool _isEditMode;
    private string? _codeError;
    private string? _nameError;

    private bool _isToastVisible;
    private string _toastMessage = string.Empty;
    private CancellationTokenSource? _toastCts;

    public ObservableCollection<SupplierRow> Suppliers { get; } = new();

    public SupplierRow? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (!SetProperty(ref _selectedSupplier, value))
                return;

            if (value is not null)
            {
                Code = value.Code;
                Name = value.Name;
                Address = value.Address;
                Contact = value.Contact;
                IsActive = value.IsActive;
            }

            UpdateCommand.RaiseCanExecuteChanged();
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                if (_isModalOpen)
                {
                    ValidateName();
                }

                CreateCommand.RaiseCanExecuteChanged();
                UpdateCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public string Code
    {
        get => _code;
        set
        {
            if (SetProperty(ref _code, value))
            {
                if (_isModalOpen)
                {
                    ValidateCode();
                }

                CreateCommand.RaiseCanExecuteChanged();
                UpdateCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public string? Address
    {
        get => _address;
        set => SetProperty(ref _address, value);
    }

    public string? Contact
    {
        get => _contact;
        set => SetProperty(ref _contact, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                CreateCommand.RaiseCanExecuteChanged();
                UpdateCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmit));
                OnPropertyChanged(nameof(HasNoRecords));
            }
        }
    }

    public bool IsModalOpen
    {
        get => _isModalOpen;
        set => SetProperty(ref _isModalOpen, value);
    }

    public bool IsEditMode
    {
        get => _isEditMode;
        set
        {
            if (SetProperty(ref _isEditMode, value))
            {
                OnPropertyChanged(nameof(ModalTitle));
                OnPropertyChanged(nameof(ModalSubmitButtonText));
            }
        }
    }

    public string ModalTitle => IsEditMode ? "Update Supplier" : "Add Supplier";

    public string ModalSubmitButtonText => IsEditMode ? "Update" : "Create";

    public string? CodeError
    {
        get => _codeError;
        set
        {
            if (SetProperty(ref _codeError, value))
            {
                OnPropertyChanged(nameof(HasCodeError));
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public bool HasCodeError => !string.IsNullOrEmpty(CodeError);

    public string? NameError
    {
        get => _nameError;
        set
        {
            if (SetProperty(ref _nameError, value))
            {
                OnPropertyChanged(nameof(HasNameError));
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public bool HasNameError => !string.IsNullOrEmpty(NameError);

    public bool CanSubmit => !IsBusy && !HasCodeError && !HasNameError &&
                             !string.IsNullOrWhiteSpace(Code) &&
                             !string.IsNullOrWhiteSpace(Name);

    public bool HasNoRecords => !IsBusy && Suppliers.Count == 0;

    public bool IsToastVisible
    {
        get => _isToastVisible;
        set => SetProperty(ref _isToastVisible, value);
    }

    public string ToastMessage
    {
        get => _toastMessage;
        set => SetProperty(ref _toastMessage, value);
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand CreateCommand { get; }
    public AsyncRelayCommand UpdateCommand { get; }

    public RelayCommand OpenCreateModalCommand { get; }
    public RelayCommand<SupplierRow> OpenEditModalCommand { get; }
    public RelayCommand CloseModalCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }

    public AdminSupplierViewModel(
        SupplierManagementService supplierManagementService,
        IExceptionLogger exceptionLogger)
    {
        _supplierManagementService = supplierManagementService;
        _exceptionLogger = exceptionLogger;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        CreateCommand = new AsyncRelayCommand(
            CreateAsync,
            () => !IsBusy && !string.IsNullOrWhiteSpace(Code) && !string.IsNullOrWhiteSpace(Name));
        UpdateCommand = new AsyncRelayCommand(
            UpdateAsync,
            () => !IsBusy && SelectedSupplier is not null && !string.IsNullOrWhiteSpace(Code) && !string.IsNullOrWhiteSpace(Name));

        OpenCreateModalCommand = new RelayCommand(OpenCreateModal);
        OpenEditModalCommand = new RelayCommand<SupplierRow>(OpenEditModal);
        CloseModalCommand = new RelayCommand(CloseModal);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanSubmit);
    }

    public void OpenCreateModal()
    {
        SelectedSupplier = null;
        _code = string.Empty;
        _name = string.Empty;
        _address = string.Empty;
        _contact = string.Empty;
        _isActive = true;
        _codeError = null;
        _nameError = null;

        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(Contact));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CodeError));
        OnPropertyChanged(nameof(NameError));
        OnPropertyChanged(nameof(HasCodeError));
        OnPropertyChanged(nameof(HasNameError));
        OnPropertyChanged(nameof(CanSubmit));

        IsEditMode = false;
        IsModalOpen = true;
    }

    public void OpenEditModal(SupplierRow? supplier)
    {
        var target = supplier ?? SelectedSupplier;
        if (target is null)
            return;

        SelectedSupplier = target;
        _code = target.Code;
        _name = target.Name;
        _address = target.Address;
        _contact = target.Contact;
        _isActive = target.IsActive;
        _codeError = null;
        _nameError = null;

        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(Contact));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CodeError));
        OnPropertyChanged(nameof(NameError));
        OnPropertyChanged(nameof(HasCodeError));
        OnPropertyChanged(nameof(HasNameError));
        OnPropertyChanged(nameof(CanSubmit));

        IsEditMode = true;
        IsModalOpen = true;
    }

    public void CloseModal()
    {
        IsModalOpen = false;
        CodeError = null;
        NameError = null;
    }

    private void ValidateCode()
    {
        CodeError = string.IsNullOrWhiteSpace(Code) ? "Supplier code is required." : null;
    }

    private void ValidateName()
    {
        NameError = string.IsNullOrWhiteSpace(Name) ? "Supplier name is required." : null;
    }

    private void ValidateAll()
    {
        ValidateCode();
        ValidateName();
    }

    private async Task SaveAsync()
    {
        ValidateAll();
        if (HasCodeError || HasNameError)
            return;

        if (IsEditMode)
        {
            await UpdateCoreAsync();
        }
        else
        {
            await CreateCoreAsync();
        }
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(skipIfInitialized: true, forceRefresh: false, cancellationToken);

    private Task LoadAsync(CancellationToken cancellationToken) =>
        LoadCoreAsync(skipIfInitialized: false, forceRefresh: true, cancellationToken);

    private async Task LoadCoreAsync(
        bool skipIfInitialized,
        bool forceRefresh,
        CancellationToken cancellationToken = default)
    {
        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            IsBusy = true;

            if (skipIfInitialized && _isInitialized)
                return;

            var result = forceRefresh
                ? await _supplierManagementService.RefreshAsync(cancellationToken)
                : await _supplierManagementService.GetAllAsync(cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                MessageBox.Show(result.Error ?? "Suppliers could not be loaded.", "Load Suppliers");
                return;
            }

            var rows = result.Value
                .Select(supplier => new SupplierRow
                {
                    Id = supplier.Id,
                    Code = supplier.Code,
                    Name = supplier.Name,
                    Address = supplier.Address,
                    Contact = supplier.Contact,
                    IsActive = supplier.IsActive,
                    Source = supplier.Source,
                    IsErpManaged = supplier.IsErpManaged
                })
                .ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            Suppliers.Clear();
            foreach (var row in rows)
                Suppliers.Add(row);

            _isInitialized = true;
            OnPropertyChanged(nameof(HasNoRecords));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Admin supplier load failed",
                nameof(LoadCoreAsync),
                BuildLogContext(nameof(LoadCoreAsync)),
                CancellationToken.None);
            MessageBox.Show(
                "Suppliers could not be loaded. Check the database connection and use Refresh to try again.",
                "Load Suppliers");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNoRecords));
            _loadLock.Release();
        }
    }

    private async Task CreateAsync()
    {
        ValidateAll();
        if (HasCodeError || HasNameError)
            return;

        await CreateCoreAsync();
    }

    private async Task CreateCoreAsync()
    {
        try
        {
            IsBusy = true;

            var result = await _supplierManagementService.CreateAsync(Code, Name, Address, Contact, IsActive);
            if (!result.IsSuccess)
            {
                MessageBox.Show(result.Error ?? "Supplier create failed.", "Create Supplier");
                return;
            }

            CloseModal();
            ClearForm();
            await LoadCoreAsync(skipIfInitialized: false, forceRefresh: false, CancellationToken.None);
            ShowToast("Supplier created successfully.");
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Admin supplier create failed", nameof(CreateAsync), BuildLogContext(nameof(CreateAsync)));
            MessageBox.Show("Supplier create failed. The error was logged.", "Create Supplier");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task UpdateAsync()
    {
        ValidateAll();
        if (HasCodeError || HasNameError)
            return;

        await UpdateCoreAsync();
    }

    private async Task UpdateCoreAsync()
    {
        try
        {
            IsBusy = true;

            if (SelectedSupplier is null)
            {
                MessageBox.Show("Select a supplier.");
                return;
            }

            if (SelectedSupplier.IsErpManaged)
            {
                MessageBox.Show("ERP-managed suppliers must be updated through ERP synchronization.", "Update Supplier");
                return;
            }

            var result = await _supplierManagementService.UpdateAsync(
                SelectedSupplier.Id,
                Code,
                Name,
                Address,
                Contact,
                IsActive);
            if (!result.IsSuccess)
            {
                MessageBox.Show(result.Error ?? "Supplier update failed.", "Update Supplier");
                return;
            }

            CloseModal();
            ClearForm();
            await LoadCoreAsync(skipIfInitialized: false, forceRefresh: false, CancellationToken.None);
            ShowToast("Supplier updated successfully.");
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Admin supplier update failed", nameof(UpdateAsync), BuildLogContext(nameof(UpdateAsync)));
            MessageBox.Show("Supplier update failed. The error was logged.", "Update Supplier");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearForm()
    {
        SelectedSupplier = null;
        Code = string.Empty;
        Name = string.Empty;
        Address = string.Empty;
        Contact = string.Empty;
        IsActive = true;
        CodeError = null;
        NameError = null;
    }

    private void ShowToast(string message)
    {
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        ToastMessage = message;
        IsToastVisible = true;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(3000, token);
                if (!token.IsCancellationRequested)
                {
                    System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        IsToastVisible = false;
                    });
                }
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    private ExceptionLogContext BuildLogContext(string methodName)
    {
        return new ExceptionLogContext
        {
            MethodName = methodName
        }
        .Add("SupplierId", SelectedSupplier?.Id)
        .Add("SupplierCode", Code)
        .Add("SupplierName", Name);
    }
}

public sealed class SupplierRow : ViewModelBase
{
    private int _id;
    private string _code = string.Empty;
    private string _name = string.Empty;
    private string? _address;
    private string? _contact;
    private bool _isActive;

    public int Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Code
    {
        get => _code;
        set => SetProperty(ref _code, value);
    }

    public string? Address
    {
        get => _address;
        set => SetProperty(ref _address, value);
    }

    public string? Contact
    {
        get => _contact;
        set => SetProperty(ref _contact, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public string Source { get; set; } = string.Empty;
    public bool IsErpManaged { get; set; }
}
