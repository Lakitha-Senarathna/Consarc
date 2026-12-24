using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.MasterData;
using TruckMate.Application.Features.MasterData.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminSupplierViewModel : ViewModelBase
{
    private readonly SupplierManagementService _supplierManagementService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private ObservableCollection<SupplierDto> _suppliers = new();
    private SupplierDto? _selectedSupplier;

    private string _code = string.Empty;
    private string _name = string.Empty;
    private string? _address;
    private string? _contact;
    private bool _isActive = true;
    private bool _isBusy;

    private bool _isModalOpen;
    private bool _isEditMode;
    private string? _codeError;
    private string? _nameError;

    private bool _isToastVisible;
    private string _toastMessage = string.Empty;
    private CancellationTokenSource? _toastCts;

    public ObservableCollection<SupplierDto> Suppliers
    {
        get => _suppliers;
        set
        {
            if (SetProperty(ref _suppliers, value))
            {
                OnPropertyChanged(nameof(HasNoRecords));
            }
        }
    }

    public SupplierDto? SelectedSupplier
    {
        get => _selectedSupplier;
        set
        {
            if (SetProperty(ref _selectedSupplier, value) && value is not null)
            {
                Code = value.Code;
                Name = value.Name;
                Address = value.Address;
                Contact = value.Contact;
                IsActive = value.IsActive;

                UpdateCommand.RaiseCanExecuteChanged();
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
    public RelayCommand<SupplierDto> OpenEditModalCommand { get; }
    public RelayCommand CloseModalCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }

    public SuperAdminSupplierViewModel(
        SupplierManagementService supplierManagementService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _supplierManagementService = supplierManagementService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        CreateCommand = new AsyncRelayCommand(CreateAsync, CanCreate);
        UpdateCommand = new AsyncRelayCommand(UpdateAsync, CanUpdate);

        OpenCreateModalCommand = new RelayCommand(OpenCreateModal);
        OpenEditModalCommand = new RelayCommand<SupplierDto>(OpenEditModal);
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

    public void OpenEditModal(SupplierDto? supplier)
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

    public Task LoadAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(forceRefresh: false, cancellationToken);

    private Task RefreshAsync(CancellationToken cancellationToken) =>
        LoadCoreAsync(forceRefresh: true, cancellationToken);

    private async Task LoadCoreAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        try
        {
            IsBusy = true;

            var result = forceRefresh
                ? await _supplierManagementService.RefreshAsync(cancellationToken)
                : await _supplierManagementService.GetAllAsync(cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Failed to load suppliers.");
                return;
            }

            Suppliers = new ObservableCollection<SupplierDto>(result.Value);
            OnPropertyChanged(nameof(HasNoRecords));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogSupplierExceptionAsync(ex, "Super Admin supplier load failed", nameof(LoadAsync));
            _dialogService.ShowError("Suppliers could not be loaded. Check the database connection and use Refresh to try again.");
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNoRecords));
        }
    }

    private bool CanCreate()
    {
        return !IsBusy && !string.IsNullOrWhiteSpace(Code) && !string.IsNullOrWhiteSpace(Name);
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
                _dialogService.ShowError(result.Error ?? "Failed to create supplier.");
                return;
            }

            CloseModal();
            ClearForm();
            await LoadAsync();
            ShowToast("Supplier created successfully.");
        }
        catch (Exception ex)
        {
            await LogSupplierExceptionAsync(ex, "Super Admin supplier create failed", nameof(CreateAsync));
            _dialogService.ShowError("Failed to create supplier. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanUpdate()
    {
        return !IsBusy
               && SelectedSupplier is not null
               && !string.IsNullOrWhiteSpace(Code)
               && !string.IsNullOrWhiteSpace(Name);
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
                _dialogService.ShowError("Select a supplier.");
                return;
            }

            if (SelectedSupplier.IsErpManaged)
            {
                _dialogService.ShowError("ERP-managed suppliers must be updated through ERP synchronization.");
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
                _dialogService.ShowError(result.Error ?? "Failed to update supplier.");
                return;
            }

            CloseModal();
            ClearForm();
            await LoadAsync();
            ShowToast("Supplier updated successfully.");
        }
        catch (Exception ex)
        {
            await LogSupplierExceptionAsync(ex, "Super Admin supplier update failed", nameof(UpdateAsync));
            _dialogService.ShowError("Failed to update supplier. The error was logged.");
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

    private Task LogSupplierExceptionAsync(Exception exception, string title, string methodName)
    {
        return LogSafelyAsync(
            _exceptionLogger,
            exception,
            title,
            methodName,
            new ExceptionLogContext { MethodName = methodName }
                .Add("SupplierId", SelectedSupplier?.Id)
                .Add("SupplierCode", Code)
                .Add("SupplierName", Name));
    }
}
