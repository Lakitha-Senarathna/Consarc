using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.System;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminTransporterViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly ITransporterRepository _transporterRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly DispatcherTimer _toastTimer;

    // ── Existing state ──────────────────────────────────────────────────────
    private TransporterRow? _selectedTransporter;
    private bool _isBusy;
    private bool _isInitialized;

    // ── Modal / UI state ───────────────────────────────────────────────────
    private bool _isModalOpen;
    private bool _isEditing;
    private string _modalName = string.Empty;
    private bool _modalIsActive = true;
    private string _nameError = string.Empty;
    private bool _hasNameError;
    private bool _isToastVisible;
    private string _toastMessage = string.Empty;

    // ── Collection ─────────────────────────────────────────────────────────
    public ObservableCollection<TransporterRow> Transporters { get; } = new();

    // ── Existing bindable properties (kept for backward-compat) ───────────
    public TransporterRow? SelectedTransporter
    {
        get => _selectedTransporter;
        set
        {
            if (!SetProperty(ref _selectedTransporter, value))
                return;

            UpdateCommand.RaiseCanExecuteChanged();
        }
    }

    // These are now used only by the existing commands internally
    public string Name
    {
        get => _modalName;
        set
        {
            if (SetProperty(ref _modalName, value))
            {
                ValidateName();
                CreateCommand.RaiseCanExecuteChanged();
                UpdateCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public bool IsActive
    {
        get => _modalIsActive;
        set => SetProperty(ref _modalIsActive, value);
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
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    // ── Modal UI properties ────────────────────────────────────────────────
    public bool IsModalOpen
    {
        get => _isModalOpen;
        set => SetProperty(ref _isModalOpen, value);
    }

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (SetProperty(ref _isEditing, value))
            {
                OnPropertyChanged(nameof(ModalTitle));
                OnPropertyChanged(nameof(ModalSubmitButtonText));
            }
        }
    }

    public string ModalTitle => IsEditing ? "Update Transporter" : "Create New Transporter";
    public string ModalSubmitButtonText => IsEditing ? "Update Transporter" : "Create Transporter";

    public string ModalName
    {
        get => _modalName;
        set
        {
            if (SetProperty(ref _modalName, value))
            {
                ValidateName();
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public bool ModalIsActive
    {
        get => _modalIsActive;
        set => SetProperty(ref _modalIsActive, value);
    }

    public string NameError
    {
        get => _nameError;
        set => SetProperty(ref _nameError, value);
    }

    public bool HasNameError
    {
        get => _hasNameError;
        set => SetProperty(ref _hasNameError, value);
    }

    public bool CanSubmit => !IsBusy && !string.IsNullOrWhiteSpace(ModalName);

    public bool HasNoRecords => Transporters.Count == 0 && !IsBusy;

    // ── Toast properties ───────────────────────────────────────────────────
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

    // ── Commands ───────────────────────────────────────────────────────────
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand CreateCommand { get; }
    public AsyncRelayCommand UpdateCommand { get; }

    // New modal commands
    public RelayCommand OpenCreateModalCommand { get; }
    public RelayCommand<TransporterRow> OpenEditModalCommand { get; }
    public RelayCommand CloseModalCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }

    public AdminTransporterViewModel(
        ITransporterRepository transporterRepository,
        IUnitOfWork unitOfWork,
        IExceptionLogger exceptionLogger)
    {
        _transporterRepository = transporterRepository;
        _unitOfWork = unitOfWork;
        _exceptionLogger = exceptionLogger;

        // Existing commands
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        CreateCommand  = new AsyncRelayCommand(CreateAsync,  () => !IsBusy && !string.IsNullOrWhiteSpace(Name));
        UpdateCommand  = new AsyncRelayCommand(UpdateAsync,  () => !IsBusy && SelectedTransporter is not null && !string.IsNullOrWhiteSpace(Name));

        // New modal commands
        OpenCreateModalCommand = new RelayCommand(OpenCreateModal);
        OpenEditModalCommand   = new RelayCommand<TransporterRow>(OpenEditModal);
        CloseModalCommand      = new RelayCommand(CloseModal);
        SaveCommand            = new AsyncRelayCommand(SaveAsync, () => CanSubmit);

        // Toast auto-hide timer
        _toastTimer = new DispatcherTimer { Interval = System.TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };

        // Keep collection count → HasNoRecords in sync
        Transporters.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoRecords));
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => LoadCoreAsync(skipIfInitialized: true);

    private Task RefreshAsync() => LoadCoreAsync(skipIfInitialized: false);

    private async Task LoadCoreAsync(bool skipIfInitialized)
    {
        await _loadLock.WaitAsync();
        try
        {
            IsBusy = true;

            if (skipIfInitialized && _isInitialized)
                return;

            Transporters.Clear();

            var transporters = await _transporterRepository.GetAllAsync();
            foreach (var transporter in transporters)
            {
                Transporters.Add(new TransporterRow
                {
                    Id       = transporter.Id,
                    Name     = transporter.Name,
                    IsActive = transporter.IsActive
                });
            }

            _isInitialized = true;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNoRecords));
            _loadLock.Release();
        }
    }

    // ── Modal open / close ─────────────────────────────────────────────────
    private void OpenCreateModal()
    {
        IsEditing    = false;
        ModalName    = string.Empty;
        ModalIsActive = true;
        Name         = string.Empty;   // keep existing property in sync
        IsActive     = true;
        ClearErrors();
        IsModalOpen  = true;
    }

    private void OpenEditModal(TransporterRow? row)
    {
        if (row is null) return;
        SelectedTransporter = row;
        IsEditing    = true;
        ModalName    = row.Name;
        ModalIsActive = row.IsActive;
        Name         = row.Name;       // keep existing property in sync
        IsActive     = row.IsActive;
        ClearErrors();
        IsModalOpen  = true;
    }

    private void CloseModal()
    {
        IsModalOpen = false;
        ClearErrors();
    }

    // ── Shared Save (Create or Update) ─────────────────────────────────────
    private Task SaveAsync() => IsEditing ? UpdateAsync() : CreateAsync();

    // ── Existing Create logic (unchanged) ─────────────────────────────────
    private async Task CreateAsync()
    {
        try
        {
            IsBusy = true;

            if (string.IsNullOrWhiteSpace(Name))
            {
                NameError    = "Transporter name is required.";
                HasNameError = true;
                return;
            }

            var normalizedName = Name.Trim();
            var existing = await _transporterRepository.GetByNormalizedNameAsync(normalizedName.ToUpperInvariant());
            if (existing is not null)
            {
                NameError    = "A transporter with this name already exists.";
                HasNameError = true;
                return;
            }

            var transporter = new TruckMate.Domain.Entities.Transporter(normalizedName);

            if (!IsActive)
                transporter.Deactivate();

            await _transporterRepository.AddAsync(transporter);
            await _unitOfWork.SaveChangesAsync();

            ClearForm();
            IsModalOpen = false;
            await RefreshAsync();
            ShowToast("Transporter created successfully.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogSafelyAsync(_exceptionLogger, ex, "Admin transporter create failed", nameof(CreateAsync), BuildLogContext(nameof(CreateAsync)));
            NameError    = "Create failed. The error was logged.";
            HasNameError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ── Existing Update logic (unchanged) ─────────────────────────────────
    private async Task UpdateAsync()
    {
        try
        {
            IsBusy = true;

            if (SelectedTransporter is null)
            {
                NameError    = "No transporter selected.";
                HasNameError = true;
                return;
            }

            var normalizedName = Name?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                NameError    = "Transporter name is required.";
                HasNameError = true;
                return;
            }

            var duplicate = await _transporterRepository.GetByNormalizedNameAsync(normalizedName.ToUpperInvariant());
            if (duplicate is not null && duplicate.Id != SelectedTransporter.Id)
            {
                NameError    = "A transporter with this name already exists.";
                HasNameError = true;
                return;
            }

            var entity = await _transporterRepository.GetByIdAsync(SelectedTransporter.Id);
            if (entity is null)
            {
                NameError    = "Transporter not found.";
                HasNameError = true;
                return;
            }

            entity.Update(normalizedName);

            if (IsActive)
                entity.Activate();
            else
                entity.Deactivate();

            await _unitOfWork.SaveChangesAsync();

            ClearForm();
            IsModalOpen = false;
            await RefreshAsync();
            ShowToast("Transporter updated successfully.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogSafelyAsync(_exceptionLogger, ex, "Admin transporter update failed", nameof(UpdateAsync), BuildLogContext(nameof(UpdateAsync)));
            NameError    = "Update failed. The error was logged.";
            HasNameError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ── Helpers ────────────────────────────────────────────────────────────
    private void ClearForm()
    {
        SelectedTransporter = null;
        Name         = string.Empty;
        ModalName    = string.Empty;
        IsActive     = true;
        ModalIsActive = true;
    }

    private void ClearErrors()
    {
        NameError    = string.Empty;
        HasNameError = false;
    }

    private void ValidateName()
    {
        if (string.IsNullOrWhiteSpace(_modalName))
        {
            NameError    = "Name is required.";
            HasNameError = true;
        }
        else
        {
            NameError    = string.Empty;
            HasNameError = false;
        }
    }

    private void ShowToast(string message)
    {
        ToastMessage   = message;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private ExceptionLogContext BuildLogContext(string methodName)
    {
        return new ExceptionLogContext
        {
            MethodName = methodName
        }
        .Add("TransporterId", SelectedTransporter?.Id)
        .Add("TransporterName", Name);
    }
}

public sealed class TransporterRow : ViewModelBase
{
    private int _id;
    private string _name = string.Empty;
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

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
