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

public sealed class AdminMaterialViewModel : ViewModelBase
{
    private readonly MaterialManagementService _materialManagementService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private MaterialRow? _selectedMaterial;
    private string _code = string.Empty;
    private string _name = string.Empty;
    private string _materialType = string.Empty;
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

    public ObservableCollection<MaterialRow> Materials { get; } = new();

    public MaterialRow? SelectedMaterial
    {
        get => _selectedMaterial;
        set
        {
            if (!SetProperty(ref _selectedMaterial, value))
                return;

            if (value is not null)
            {
                Code = value.Code;
                Name = value.Name;
                MaterialType = value.MaterialType;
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

    public string MaterialType
    {
        get => _materialType;
        set
        {
            if (SetProperty(ref _materialType, value))
            {
                CreateCommand.RaiseCanExecuteChanged();
                UpdateCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
            }
        }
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

    public string ModalTitle => IsEditMode ? "Update Material" : "Create New Material";

    public string ModalSubmitButtonText => IsEditMode ? "Update Material" : "Create Material";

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

    public bool HasNoRecords => !IsBusy && Materials.Count == 0;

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
    public RelayCommand<MaterialRow> OpenEditModalCommand { get; }
    public RelayCommand CloseModalCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }

    public AdminMaterialViewModel(
        MaterialManagementService materialManagementService,
        IExceptionLogger exceptionLogger)
    {
        _materialManagementService = materialManagementService;
        _exceptionLogger = exceptionLogger;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        CreateCommand = new AsyncRelayCommand(
            CreateAsync,
            () => !IsBusy && !string.IsNullOrWhiteSpace(Code) && !string.IsNullOrWhiteSpace(Name));
        UpdateCommand = new AsyncRelayCommand(
            UpdateAsync,
            () => !IsBusy && SelectedMaterial is not null && !string.IsNullOrWhiteSpace(Code) && !string.IsNullOrWhiteSpace(Name));

        OpenCreateModalCommand = new RelayCommand(OpenCreateModal);
        OpenEditModalCommand = new RelayCommand<MaterialRow>(OpenEditModal);
        CloseModalCommand = new RelayCommand(CloseModal);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanSubmit);
    }

    public void OpenCreateModal()
    {
        SelectedMaterial = null;
        _code = string.Empty;
        _name = string.Empty;
        _materialType = string.Empty;
        _isActive = true;
        _codeError = null;
        _nameError = null;

        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(MaterialType));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CodeError));
        OnPropertyChanged(nameof(NameError));
        OnPropertyChanged(nameof(HasCodeError));
        OnPropertyChanged(nameof(HasNameError));
        OnPropertyChanged(nameof(CanSubmit));

        IsEditMode = false;
        IsModalOpen = true;
    }

    public void OpenEditModal(MaterialRow? material)
    {
        var target = material ?? SelectedMaterial;
        if (target is null)
            return;

        SelectedMaterial = target;
        _code = target.Code;
        _name = target.Name;
        _materialType = target.MaterialType;
        _isActive = target.IsActive;
        _codeError = null;
        _nameError = null;

        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(MaterialType));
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
        CodeError = string.IsNullOrWhiteSpace(Code) ? "Material code is required." : null;
    }

    private void ValidateName()
    {
        NameError = string.IsNullOrWhiteSpace(Name) ? "Material name is required." : null;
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
                ? await _materialManagementService.RefreshAsync(cancellationToken)
                : await _materialManagementService.GetAllAsync(cancellationToken);
            if (!result.IsSuccess || result.Value is null)
            {
                MessageBox.Show(result.Error ?? "Materials could not be loaded.", "Load Materials");
                return;
            }

            var rows = result.Value
                .Select(material => new MaterialRow
                {
                    Id = material.Id,
                    Code = material.Code,
                    Name = material.Name,
                    MaterialType = material.MaterialType,
                    IsActive = material.IsActive,
                    Source = material.Source,
                    IsErpManaged = material.IsErpManaged
                })
                .ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            Materials.Clear();
            foreach (var row in rows)
                Materials.Add(row);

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
                "Admin material load failed",
                nameof(LoadCoreAsync),
                BuildLogContext(nameof(LoadCoreAsync)),
                CancellationToken.None);
            MessageBox.Show(
                "Materials could not be loaded. Check the database connection and use Refresh to try again.",
                "Load Materials");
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

            var result = await _materialManagementService.CreateAsync(Code, Name, MaterialType, IsActive);
            if (!result.IsSuccess)
            {
                MessageBox.Show(result.Error ?? "Material create failed.", "Create Material");
                return;
            }

            CloseModal();
            ClearForm();
            await LoadCoreAsync(skipIfInitialized: false, forceRefresh: false, CancellationToken.None);
            ShowToast("Material created successfully.");
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Admin material create failed", nameof(CreateAsync), BuildLogContext(nameof(CreateAsync)));
            MessageBox.Show("Material create failed. The error was logged.", "Create Material");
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

            if (SelectedMaterial is null)
            {
                MessageBox.Show("Select a material.");
                return;
            }

            if (SelectedMaterial.IsErpManaged)
            {
                MessageBox.Show("ERP-managed materials must be updated through ERP synchronization.", "Update Material");
                return;
            }

            var result = await _materialManagementService.UpdateAsync(
                SelectedMaterial.Id,
                Code,
                Name,
                MaterialType,
                IsActive);
            if (!result.IsSuccess)
            {
                MessageBox.Show(result.Error ?? "Material update failed.", "Update Material");
                return;
            }

            CloseModal();
            ClearForm();
            await LoadCoreAsync(skipIfInitialized: false, forceRefresh: false, CancellationToken.None);
            ShowToast("Material updated successfully.");
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, "Admin material update failed", nameof(UpdateAsync), BuildLogContext(nameof(UpdateAsync)));
            MessageBox.Show("Material update failed. The error was logged.", "Update Material");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearForm()
    {
        SelectedMaterial = null;
        Code = string.Empty;
        Name = string.Empty;
        MaterialType = string.Empty;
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
        .Add("MaterialId", SelectedMaterial?.Id)
        .Add("MaterialCode", Code)
        .Add("MaterialName", Name)
        .Add("MaterialType", MaterialType);
    }
}

public sealed class MaterialRow : ViewModelBase
{
    private int _id;
    private string _code = string.Empty;
    private string _name = string.Empty;
    private string _materialType = string.Empty;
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

    public string MaterialType
    {
        get => _materialType;
        set => SetProperty(ref _materialType, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public string Source { get; set; } = string.Empty;
    public bool IsErpManaged { get; set; }
}
