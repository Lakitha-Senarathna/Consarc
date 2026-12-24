using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Security;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class UserManagementViewModel : ViewModelBase
{
    private readonly UserManagementService _userManagementService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private ObservableCollection<UserRowItem> _users = new();
    private ObservableCollection<RoleDto> _roles = new();
    private UserRowItem? _selectedUser;
    private bool _isBusy;

    // Create User Modal State
    private bool _isCreateModalOpen;
    private string _newUsername = string.Empty;
    private string _newPassword = string.Empty;
    private RoleDto? _selectedCreateRole;
    private bool _newIsActive = true;
    private string? _usernameError;
    private string? _passwordError;
    private string? _roleError;

    // Reset Password Modal State
    private bool _isResetPasswordModalOpen;
    private UserRowItem? _selectedUserForReset;
    private string _resetPasswordText = string.Empty;
    private string? _resetPasswordError;

    // Toast Notification State
    private bool _isToastVisible;
    private string _toastMessage = string.Empty;
    private CancellationTokenSource? _toastCts;

    public event Action? RequestClearPasswords;

    public ObservableCollection<UserRowItem> Users
    {
        get => _users;
        set
        {
            if (SetProperty(ref _users, value))
            {
                OnPropertyChanged(nameof(HasNoRecords));
            }
        }
    }

    public ObservableCollection<RoleDto> Roles
    {
        get => _roles;
        set => SetProperty(ref _roles, value);
    }

    public UserRowItem? SelectedUser
    {
        get => _selectedUser;
        set => SetProperty(ref _selectedUser, value);
    }

    public bool HasNoRecords => Users.Count == 0;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
                SaveCreateUserCommand.RaiseCanExecuteChanged();
                SaveResetPasswordCommand.RaiseCanExecuteChanged();
            }
        }
    }

    #region Create User Modal Properties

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
                {
                    UsernameError = string.IsNullOrWhiteSpace(value) ? "Username is required." : null;
                }
                SaveCreateUserCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmitCreateUser));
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
                {
                    PasswordError = string.IsNullOrWhiteSpace(value) ? "Password is required." : null;
                }
                SaveCreateUserCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmitCreateUser));
            }
        }
    }

    public RoleDto? SelectedCreateRole
    {
        get => _selectedCreateRole;
        set
        {
            if (SetProperty(ref _selectedCreateRole, value))
            {
                if (_isCreateModalOpen && !string.IsNullOrEmpty(_roleError))
                {
                    RoleError = value is null ? "Role is required." : null;
                }
                SaveCreateUserCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanSubmitCreateUser));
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
            {
                OnPropertyChanged(nameof(HasUsernameError));
            }
        }
    }

    public bool HasUsernameError => !string.IsNullOrEmpty(UsernameError);

    public string? PasswordError
    {
        get => _passwordError;
        set
        {
            if (SetProperty(ref _passwordError, value))
            {
                OnPropertyChanged(nameof(HasPasswordError));
            }
        }
    }

    public bool HasPasswordError => !string.IsNullOrEmpty(PasswordError);

    public string? RoleError
    {
        get => _roleError;
        set
        {
            if (SetProperty(ref _roleError, value))
            {
                OnPropertyChanged(nameof(HasRoleError));
            }
        }
    }

    public bool HasRoleError => !string.IsNullOrEmpty(RoleError);

    public bool CanSubmitCreateUser =>
        !IsBusy &&
        !string.IsNullOrWhiteSpace(NewUsername) &&
        !string.IsNullOrWhiteSpace(NewPassword) &&
        SelectedCreateRole is not null;

    #endregion

    #region Reset Password Modal Properties

    public bool IsResetPasswordModalOpen
    {
        get => _isResetPasswordModalOpen;
        set => SetProperty(ref _isResetPasswordModalOpen, value);
    }

    public UserRowItem? SelectedUserForReset
    {
        get => _selectedUserForReset;
        set => SetProperty(ref _selectedUserForReset, value);
    }

    public string ResetPasswordText
    {
        get => _resetPasswordText;
        set
        {
            if (SetProperty(ref _resetPasswordText, value))
            {
                if (_isResetPasswordModalOpen && !string.IsNullOrEmpty(_resetPasswordError))
                {
                    ResetPasswordError = string.IsNullOrWhiteSpace(value) ? "Password is required." : null;
                }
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
            {
                OnPropertyChanged(nameof(HasResetPasswordError));
            }
        }
    }

    public bool HasResetPasswordError => !string.IsNullOrEmpty(ResetPasswordError);

    public bool CanSubmitResetPassword =>
        !IsBusy &&
        SelectedUserForReset is not null &&
        !string.IsNullOrWhiteSpace(ResetPasswordText);

    #endregion

    #region Toast Notification Properties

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
    public AsyncRelayCommand SaveCreateUserCommand { get; }

    public RelayCommand<UserRowItem> OpenResetPasswordModalCommand { get; }
    public RelayCommand CloseResetPasswordModalCommand { get; }
    public AsyncRelayCommand SaveResetPasswordCommand { get; }

    #endregion

    public UserManagementViewModel(
        UserManagementService userManagementService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        OpenCreateModalCommand = new RelayCommand(OpenCreateModal);
        CloseCreateModalCommand = new RelayCommand(CloseCreateModal);
        SaveCreateUserCommand = new AsyncRelayCommand(CreateUserAsync, () => CanSubmitCreateUser);

        OpenResetPasswordModalCommand = new RelayCommand<UserRowItem>(OpenResetPasswordModal);
        CloseResetPasswordModalCommand = new RelayCommand(CloseResetPasswordModal);
        SaveResetPasswordCommand = new AsyncRelayCommand(ResetPasswordAsync, () => CanSubmitResetPassword);
    }

    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;

            var rolesResult = await _userManagementService.GetRolesAsync();
            if (rolesResult.IsSuccess && rolesResult.Value is not null)
            {
                Roles = new ObservableCollection<RoleDto>(rolesResult.Value);
            }

            var usersResult = await _userManagementService.GetAllAsync();
            if (usersResult.IsSuccess && usersResult.Value is not null)
            {
                var userRows = usersResult.Value
                    .Select(dto => new UserRowItem(
                        dto,
                        Roles,
                        OnUserRoleChangedAsync,
                        OnUserStatusChangedAsync))
                    .ToList();

                Users = new ObservableCollection<UserRowItem>(userRows);
            }
        }
        catch (Exception ex)
        {
            await LogUserExceptionAsync(ex, "User management load failed", nameof(LoadAsync));
            _dialogService.ShowError("Failed to load users. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    #region In-Table Actions

    private async Task OnUserRoleChangedAsync(UserRowItem item)
    {
        if (item.SelectedRole is null)
            return;

        try
        {
            item.IsUpdating = true;
            var result = await _userManagementService.UpdateAsync(
                item.Id,
                item.SelectedRole.Id,
                item.IsActive);

            if (!result.IsSuccess)
            {
                item.RollbackRole();
                _dialogService.ShowError(result.Error ?? "Failed to update user role.");
                return;
            }

            item.RememberState();
            ShowToast($"Role updated to '{item.SelectedRole.RoleName}' for '{item.Username}'.");
        }
        catch (Exception ex)
        {
            item.RollbackRole();
            await LogUserExceptionAsync(ex, "User role update failed", nameof(OnUserRoleChangedAsync), item.Username, item.Id);
            _dialogService.ShowError("Failed to update user role. The error was logged.");
        }
        finally
        {
            item.IsUpdating = false;
        }
    }

    private async Task OnUserStatusChangedAsync(UserRowItem item)
    {
        try
        {
            item.IsUpdating = true;
            var result = await _userManagementService.UpdateAsync(
                item.Id,
                item.RoleId,
                item.IsActive);

            if (!result.IsSuccess)
            {
                item.RollbackStatus();
                _dialogService.ShowError(result.Error ?? "Failed to update user status.");
                return;
            }

            item.RememberState();
            var statusStr = item.IsActive ? "Active" : "Inactive";
            ShowToast($"Access updated: '{item.Username}' is now {statusStr}.");
        }
        catch (Exception ex)
        {
            item.RollbackStatus();
            await LogUserExceptionAsync(ex, "User status update failed", nameof(OnUserStatusChangedAsync), item.Username, item.Id);
            _dialogService.ShowError("Failed to update user status. The error was logged.");
        }
        finally
        {
            item.IsUpdating = false;
        }
    }

    #endregion

    #region Create User Modal Methods

    private void OpenCreateModal()
    {
        NewUsername = string.Empty;
        NewPassword = string.Empty;
        SelectedCreateRole = Roles.FirstOrDefault(r => r.RoleName.Equals("Operator", StringComparison.OrdinalIgnoreCase)) ?? Roles.FirstOrDefault();
        NewIsActive = true;
        UsernameError = null;
        PasswordError = null;
        RoleError = null;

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
        RoleError = null;

        RequestClearPasswords?.Invoke();
    }

    private async Task CreateUserAsync()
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

        if (SelectedCreateRole is null)
        {
            RoleError = "Role is required.";
            hasError = true;
        }

        if (hasError)
            return;

        try
        {
            IsBusy = true;

            var result = await _userManagementService.CreateAsync(
                NewUsername.Trim(),
                NewPassword,
                SelectedCreateRole!.Id,
                NewIsActive);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to create user.");
                return;
            }

            var createdName = NewUsername.Trim();
            CloseCreateModal();
            await LoadAsync();
            ShowToast($"User '{createdName}' created successfully.");
        }
        catch (Exception ex)
        {
            await LogUserExceptionAsync(ex, "User create failed", nameof(CreateUserAsync), NewUsername);
            _dialogService.ShowError("Failed to create user. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    #endregion

    #region Reset Password Modal Methods

    private void OpenResetPasswordModal(UserRowItem? user)
    {
        if (user is null)
            return;

        SelectedUserForReset = user;
        ResetPasswordText = string.Empty;
        ResetPasswordError = null;

        RequestClearPasswords?.Invoke();
        IsResetPasswordModalOpen = true;
    }

    private void CloseResetPasswordModal()
    {
        IsResetPasswordModalOpen = false;
        SelectedUserForReset = null;
        ResetPasswordText = string.Empty;
        ResetPasswordError = null;

        RequestClearPasswords?.Invoke();
    }

    private async Task ResetPasswordAsync()
    {
        if (SelectedUserForReset is null)
            return;

        if (string.IsNullOrWhiteSpace(ResetPasswordText))
        {
            ResetPasswordError = "Password cannot be empty.";
            return;
        }

        try
        {
            IsBusy = true;

            var result = await _userManagementService.ResetPasswordAsync(
                SelectedUserForReset.Id,
                ResetPasswordText);

            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to reset password.");
                return;
            }

            var targetUsername = SelectedUserForReset.Username;
            CloseResetPasswordModal();
            ShowToast($"Password reset successfully for '{targetUsername}'.");
        }
        catch (Exception ex)
        {
            await LogUserExceptionAsync(ex, "User password reset failed", nameof(ResetPasswordAsync), SelectedUserForReset.Username, SelectedUserForReset.Id);
            _dialogService.ShowError("Failed to reset password. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    #endregion

    #region Toast Notification Helper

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

    private Task LogUserExceptionAsync(Exception exception, string title, string methodName, string? username = null, int? userId = null)
    {
        var context = new ExceptionLogContext
        {
            MethodName = methodName,
            Username = username ?? (string.IsNullOrWhiteSpace(NewUsername) ? SelectedUser?.Username : NewUsername)
        }
        .Add("UserId", userId ?? SelectedUser?.Id)
        .Add("SelectedRoleId", SelectedCreateRole?.Id);

        return LogSafelyAsync(_exceptionLogger, exception, title, methodName, context);
    }
}

public sealed class UserRowItem : ViewModelBase
{
    private readonly Func<UserRowItem, Task> _onRoleChanged;
    private readonly Func<UserRowItem, Task> _onStatusChanged;

    private int _id;
    private string _username = string.Empty;
    private int _roleId;
    private string _roleName = string.Empty;
    private bool _isActive;
    private RoleDto? _selectedRole;
    private RoleDto? _previousRole;
    private bool _previousIsActive;
    private bool _isUpdating;
    private bool _isInitializing;

    public UserRowItem(
        UserManagementDto dto,
        IReadOnlyCollection<RoleDto> availableRoles,
        Func<UserRowItem, Task> onRoleChanged,
        Func<UserRowItem, Task> onStatusChanged)
    {
        _onRoleChanged = onRoleChanged;
        _onStatusChanged = onStatusChanged;

        _isInitializing = true;
        try
        {
            _id = dto.Id;
            _username = dto.Username;
            _roleId = dto.RoleId;
            _roleName = dto.RoleName;
            _isActive = dto.IsActive;
            _previousIsActive = dto.IsActive;

            _selectedRole = availableRoles.FirstOrDefault(r => r.Id == dto.RoleId);
            _previousRole = _selectedRole;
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

    public int RoleId
    {
        get => _roleId;
        set => SetProperty(ref _roleId, value);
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
                {
                    _ = _onStatusChanged(this);
                }
            }
        }
    }

    public string StatusText => IsActive ? "Active" : "Inactive";

    public RoleDto? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (SetProperty(ref _selectedRole, value))
            {
                if (value is not null)
                {
                    RoleId = value.Id;
                    RoleName = value.RoleName;
                }

                if (!_isInitializing && !_isUpdating)
                {
                    _ = _onRoleChanged(this);
                }
            }
        }
    }

    public bool IsUpdating
    {
        get => _isUpdating;
        set
        {
            if (SetProperty(ref _isUpdating, value))
            {
                OnPropertyChanged(nameof(IsNotUpdating));
            }
        }
    }

    public bool IsNotUpdating => !IsUpdating;

    public void RememberState()
    {
        _previousRole = SelectedRole;
        _previousIsActive = IsActive;
    }

    public void RollbackRole()
    {
        _isUpdating = true;
        try
        {
            SelectedRole = _previousRole;
            if (_previousRole is not null)
            {
                RoleId = _previousRole.Id;
                RoleName = _previousRole.RoleName;
            }
        }
        finally
        {
            _isUpdating = false;
        }
    }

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
