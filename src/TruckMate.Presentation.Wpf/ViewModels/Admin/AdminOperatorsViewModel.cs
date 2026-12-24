using System.Collections.ObjectModel;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.DTOs.Security;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminOperatorsViewModel : ViewModelBase
{
    private const string OperatorRoleName = "Operator";
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DialogService _dialogService;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private bool _isInitialized;
    private bool _isBusy;

    // Create Modal State
    private bool _isCreateModalOpen;
    private string _newUsername = string.Empty;
    private string _newPassword = string.Empty;
    private bool _newIsActive = true;
    private string? _usernameError;
    private string? _passwordError;

    // Reset Password Modal State
    private bool _isResetPasswordModalOpen;
    private OperatorRowItem? _selectedOperatorForReset;
    private string _resetPasswordText = string.Empty;
    private string? _resetPasswordError;

    // Toast Notification State
    private bool _isToastVisible;
    private string _toastMessage = string.Empty;
    private CancellationTokenSource? _toastCts;

    public event Action? RequestClearPasswords;

    public AdminOperatorsViewModel(
        IServiceScopeFactory scopeFactory,
        DialogService dialogService)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        OpenCreateModalCommand = new RelayCommand(OpenCreateModal);
        CloseCreateModalCommand = new RelayCommand(CloseCreateModal);
        SaveCreateOperatorCommand = new AsyncRelayCommand(CreateOperatorAsync, () => CanSubmitCreate);

        OpenResetPasswordModalCommand = new RelayCommand<OperatorRowItem>(OpenResetPasswordModal);
        CloseResetPasswordModalCommand = new RelayCommand(CloseResetPasswordModal);
        SaveResetPasswordCommand = new AsyncRelayCommand(ResetPasswordAsync, () => CanSubmitResetPassword);
    }

    public ObservableCollection<OperatorRowItem> Operators { get; } = new();

    public bool HasNoRecords => Operators.Count == 0;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                SaveCreateOperatorCommand.RaiseCanExecuteChanged();
                SaveResetPasswordCommand.RaiseCanExecuteChanged();
            }
        }
    }

    #region Create Modal Properties

    public bool IsCreateModalOpen
    {
        get => _isCreateModalOpen;
        set => SetProperty(ref _isCreateModalOpen, value);
    }

    public string NewUsername
    {
        get => _newUsername;
        set
        {
            if (SetProperty(ref _newUsername, value))
            {
                if (_isCreateModalOpen && !string.IsNullOrEmpty(_usernameError))
                    UsernameError = string.IsNullOrWhiteSpace(value) ? "Username is required." : null;

                SaveCreateOperatorCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmitCreate));
            }
        }
    }

    public string NewPassword
    {
        get => _newPassword;
        set
        {
            if (SetProperty(ref _newPassword, value))
            {
                if (_isCreateModalOpen && !string.IsNullOrEmpty(_passwordError))
                    PasswordError = string.IsNullOrWhiteSpace(value) ? "Password is required." : null;

                SaveCreateOperatorCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmitCreate));
            }
        }
    }

    public bool NewIsActive
    {
        get => _newIsActive;
        set => SetProperty(ref _newIsActive, value);
    }

    public string? UsernameError
    {
        get => _usernameError;
        set
        {
            if (SetProperty(ref _usernameError, value))
                OnPropertyChanged(nameof(HasUsernameError));
        }
    }

    public bool HasUsernameError => !string.IsNullOrEmpty(UsernameError);

    public string? PasswordError
    {
        get => _passwordError;
        set
        {
            if (SetProperty(ref _passwordError, value))
                OnPropertyChanged(nameof(HasPasswordError));
        }
    }

    public bool HasPasswordError => !string.IsNullOrEmpty(PasswordError);

    public bool CanSubmitCreate =>
        !IsBusy &&
        !string.IsNullOrWhiteSpace(NewUsername) &&
        !string.IsNullOrWhiteSpace(NewPassword);

    #endregion

    #region Reset Password Modal Properties

    public bool IsResetPasswordModalOpen
    {
        get => _isResetPasswordModalOpen;
        set => SetProperty(ref _isResetPasswordModalOpen, value);
    }

    public OperatorRowItem? SelectedOperatorForReset
    {
        get => _selectedOperatorForReset;
        set => SetProperty(ref _selectedOperatorForReset, value);
    }

    public string ResetPasswordText
    {
        get => _resetPasswordText;
        set
        {
            if (SetProperty(ref _resetPasswordText, value))
            {
                if (_isResetPasswordModalOpen && !string.IsNullOrEmpty(_resetPasswordError))
                    ResetPasswordError = string.IsNullOrWhiteSpace(value) ? "Password is required." : null;

                SaveResetPasswordCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmitResetPassword));
            }
        }
    }

    public string? ResetPasswordError
    {
        get => _resetPasswordError;
        set
        {
            if (SetProperty(ref _resetPasswordError, value))
                OnPropertyChanged(nameof(HasResetPasswordError));
        }
    }

    public bool HasResetPasswordError => !string.IsNullOrEmpty(ResetPasswordError);

    public bool CanSubmitResetPassword =>
        !IsBusy &&
        SelectedOperatorForReset is not null &&
        !string.IsNullOrWhiteSpace(ResetPasswordText);

    #endregion

    #region Toast Properties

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

    #endregion

    #region Commands

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenCreateModalCommand { get; }
    public RelayCommand CloseCreateModalCommand { get; }
    public AsyncRelayCommand SaveCreateOperatorCommand { get; }

    public RelayCommand<OperatorRowItem> OpenResetPasswordModalCommand { get; }
    public RelayCommand CloseResetPasswordModalCommand { get; }
    public AsyncRelayCommand SaveResetPasswordCommand { get; }

    #endregion

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(skipIfInitialized: true, cancellationToken);

    private Task LoadAsync(CancellationToken cancellationToken) =>
        LoadCoreAsync(skipIfInitialized: false, cancellationToken);

    private async Task LoadCoreAsync(bool skipIfInitialized, CancellationToken cancellationToken)
    {
        await _loadLock.WaitAsync(cancellationToken);

        try
        {
            if (skipIfInitialized && _isInitialized)
                return;

            IsBusy = true;

            using var scope = _scopeFactory.CreateScope();
            var userService = scope.ServiceProvider.GetRequiredService<UserManagementService>();
            var usersResult = await userService.GetAllAsync(cancellationToken);

            if (!usersResult.IsSuccess || usersResult.Value is null)
            {
                _dialogService.ShowError(usersResult.Error ?? "Failed to load operators.", "Admin Operators");
                return;
            }

            Operators.Clear();

            foreach (var user in usersResult.Value
                         .Where(x => string.Equals(x.RoleName, OperatorRoleName, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(x => x.Username))
            {
                Operators.Add(new OperatorRowItem(user, OnOperatorStatusChangedAsync));
            }

            OnPropertyChanged(nameof(HasNoRecords));
            _isInitialized = true;
        }
        finally
        {
            IsBusy = false;
            _loadLock.Release();
        }
    }

    #region In-Table Actions

    private async Task OnOperatorStatusChangedAsync(OperatorRowItem item)
    {
        try
        {
            item.IsUpdating = true;

            using var scope = _scopeFactory.CreateScope();
            var userService = scope.ServiceProvider.GetRequiredService<UserManagementService>();
            var operatorRole = await GetOperatorRoleAsync(userService, CancellationToken.None);
            if (operatorRole is null)
            {
                item.RollbackStatus();
                return;
            }

            var result = await userService.UpdateAsync(
                item.Id,
                operatorRole.Id,
                item.IsActive,
                CancellationToken.None);

            if (!result.IsSuccess)
            {
                item.RollbackStatus();
                _dialogService.ShowError(result.Error ?? "Failed to update operator status.", "Admin Operators");
                return;
            }

            item.RememberState();
            var statusStr = item.IsActive ? "Active" : "Inactive";
            ShowToast($"Access updated: '{item.Username}' is now {statusStr}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            item.RollbackStatus();
            _dialogService.ShowError($"Failed to update operator status. {ex.Message}", "Admin Operators");
        }
        finally
        {
            item.IsUpdating = false;
        }
    }

    #endregion

    #region Create Modal Methods

    private void OpenCreateModal()
    {
        NewUsername = string.Empty;
        NewPassword = string.Empty;
        NewIsActive = true;
        UsernameError = null;
        PasswordError = null;

        RequestClearPasswords?.Invoke();
        IsCreateModalOpen = true;
    }

    private void CloseCreateModal()
    {
        IsCreateModalOpen = false;
        NewUsername = string.Empty;
        NewPassword = string.Empty;
        UsernameError = null;
        PasswordError = null;

        RequestClearPasswords?.Invoke();
    }

    private async Task CreateOperatorAsync(CancellationToken cancellationToken)
    {
        bool hasError = false;

        if (string.IsNullOrWhiteSpace(NewUsername))
        {
            UsernameError = "Username is required.";
            hasError = true;
        }

        if (string.IsNullOrWhiteSpace(NewPassword))
        {
            PasswordError = "Password is required.";
            hasError = true;
        }

        if (hasError)
            return;

        try
        {
            IsBusy = true;

            if (Operators.Any(x => string.Equals(x.Username, NewUsername.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                UsernameError = "Username already exists.";
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var userService = scope.ServiceProvider.GetRequiredService<UserManagementService>();
            var operatorRole = await GetOperatorRoleAsync(userService, cancellationToken);
            if (operatorRole is null)
                return;

            var result = await userService.CreateAsync(
                NewUsername.Trim(),
                NewPassword,
                operatorRole.Id,
                NewIsActive,
                cancellationToken);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to create operator.", "Admin Operators");
                return;
            }

            var createdName = NewUsername.Trim();
            CloseCreateModal();
            await LoadCoreAsync(skipIfInitialized: false, cancellationToken);
            ShowToast($"Operator '{createdName}' created successfully.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _dialogService.ShowError($"Failed to create operator. {ex.Message}", "Admin Operators");
        }
        finally
        {
            IsBusy = false;
        }
    }

    #endregion

    #region Reset Password Modal Methods

    private void OpenResetPasswordModal(OperatorRowItem? item)
    {
        if (item is null)
            return;

        SelectedOperatorForReset = item;
        ResetPasswordText = string.Empty;
        ResetPasswordError = null;

        RequestClearPasswords?.Invoke();
        IsResetPasswordModalOpen = true;
    }

    private void CloseResetPasswordModal()
    {
        IsResetPasswordModalOpen = false;
        SelectedOperatorForReset = null;
        ResetPasswordText = string.Empty;
        ResetPasswordError = null;

        RequestClearPasswords?.Invoke();
    }

    private async Task ResetPasswordAsync(CancellationToken cancellationToken)
    {
        if (SelectedOperatorForReset is null)
            return;

        if (string.IsNullOrWhiteSpace(ResetPasswordText))
        {
            ResetPasswordError = "Password cannot be empty.";
            return;
        }

        try
        {
            IsBusy = true;

            using var scope = _scopeFactory.CreateScope();
            var userService = scope.ServiceProvider.GetRequiredService<UserManagementService>();
            var result = await userService.ResetPasswordAsync(
                SelectedOperatorForReset.Id,
                ResetPasswordText,
                cancellationToken);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to reset password.", "Admin Operators");
                return;
            }

            var targetUsername = SelectedOperatorForReset.Username;
            CloseResetPasswordModal();
            ShowToast($"Password reset successfully for '{targetUsername}'.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _dialogService.ShowError($"Failed to reset password. {ex.Message}", "Admin Operators");
        }
        finally
        {
            IsBusy = false;
        }
    }

    #endregion

    #region Toast Helper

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

    #endregion

    private async Task<RoleDto?> GetOperatorRoleAsync(
        UserManagementService userService,
        CancellationToken cancellationToken)
    {
        var rolesResult = await userService.GetRolesAsync(cancellationToken);
        if (!rolesResult.IsSuccess || rolesResult.Value is null)
        {
            _dialogService.ShowError(rolesResult.Error ?? "Operator role could not be loaded.", "Admin Operators");
            return null;
        }

        var role = rolesResult.Value.FirstOrDefault(
            x => string.Equals(x.RoleName, OperatorRoleName, StringComparison.OrdinalIgnoreCase));

        if (role is null)
            _dialogService.ShowError("Operator role was not found.", "Admin Operators");

        return role;
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        RefreshCommand.Cancel();
        SaveCreateOperatorCommand.Cancel();
        SaveResetPasswordCommand.Cancel();
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _loadLock.Dispose();

        base.Dispose();
    }
}

public sealed class OperatorRowItem : ViewModelBase
{
    private readonly Func<OperatorRowItem, Task> _onStatusChanged;

    private int _id;
    private string _username = string.Empty;
    private string _roleName = string.Empty;
    private bool _isActive;
    private bool _previousIsActive;
    private bool _isUpdating;
    private bool _isInitializing;

    public OperatorRowItem(UserManagementDto dto, Func<OperatorRowItem, Task> onStatusChanged)
    {
        _onStatusChanged = onStatusChanged;

        _isInitializing = true;
        try
        {
            _id = dto.Id;
            _username = dto.Username;
            _roleName = dto.RoleName;
            _isActive = dto.IsActive;
            _previousIsActive = dto.IsActive;
        }
        finally
        {
            _isInitializing = false;
        }
    }

    public int Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    public string RoleName
    {
        get => _roleName;
        set => SetProperty(ref _roleName, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
            {
                OnPropertyChanged(nameof(StatusText));
                if (!_isInitializing && !_isUpdating)
                    _ = _onStatusChanged(this);
            }
        }
    }

    public string StatusText => IsActive ? "Active" : "Inactive";

    public bool IsUpdating
    {
        get => _isUpdating;
        set
        {
            if (SetProperty(ref _isUpdating, value))
                OnPropertyChanged(nameof(IsNotUpdating));
        }
    }

    public bool IsNotUpdating => !IsUpdating;

    public void RememberState() => _previousIsActive = IsActive;

    public void RollbackStatus()
    {
        _isUpdating = true;
        try
        {
            IsActive = _previousIsActive;
            OnPropertyChanged(nameof(StatusText));
        }
        finally
        {
            _isUpdating = false;
        }
    }
}
