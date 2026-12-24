using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.Views;
using TruckMate.Presentation.Wpf.Views.Admin;
using TruckMate.Presentation.Wpf.Views.Audit;
using TruckMate.Presentation.Wpf.Views.Operator;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;

namespace TruckMate.Presentation.Wpf.ViewModels;

public sealed class LoginViewModel : ViewModelBase
{
    private readonly IAuthenticationService _authenticationService;
    private readonly ISuperAdminAuthenticationService _superAdminAuthenticationService;
    private readonly CurrentSessionService _currentSessionService;
    private readonly DialogService _dialogService;
    private readonly IUserContext _userContext;
    private readonly IExceptionLogger _exceptionLogger;

    private readonly Func<SuperAdminWindow> _superAdminWindowFactory;
    private readonly Func<AdminWindow> _adminWindowFactory;
    private readonly Func<AuditWindow> _auditWindowFactory;
    private readonly Func<OperatorWindow> _operatorWindowFactory;

    private string _username = string.Empty;
    private string _password = string.Empty;
    private bool _isBusy;
    private bool _isDevMode;

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
                LoginCommand.RaiseCanExecuteChanged();
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
                LoginCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
                LoginCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsDevMode
    {
        get => _isDevMode;
        set => SetProperty(ref _isDevMode, value);
    }

    public AsyncRelayCommand LoginCommand { get; }

    public LoginViewModel(
        IAuthenticationService authenticationService,
        ISuperAdminAuthenticationService superAdminAuthenticationService,
        CurrentSessionService currentSessionService,
        DialogService dialogService,
        IUserContext userContext,
        IExceptionLogger exceptionLogger,
        Func<SuperAdminWindow> superAdminWindowFactory,
        Func<AdminWindow> adminWindowFactory,
        Func<AuditWindow> auditWindowFactory,
        Func<OperatorWindow> operatorWindowFactory)
    {
        _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
        _superAdminAuthenticationService = superAdminAuthenticationService ?? throw new ArgumentNullException(nameof(superAdminAuthenticationService));
        _currentSessionService = currentSessionService ?? throw new ArgumentNullException(nameof(currentSessionService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));
        _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));

        _superAdminWindowFactory = superAdminWindowFactory ?? throw new ArgumentNullException(nameof(superAdminWindowFactory));
        _adminWindowFactory = adminWindowFactory ?? throw new ArgumentNullException(nameof(adminWindowFactory));
        _auditWindowFactory = auditWindowFactory ?? throw new ArgumentNullException(nameof(auditWindowFactory));
        _operatorWindowFactory = operatorWindowFactory ?? throw new ArgumentNullException(nameof(operatorWindowFactory));

        LoginCommand = new AsyncRelayCommand(LoginAsync, CanLogin);
    }

    private bool CanLogin()
    {
        return !IsBusy
            && !string.IsNullOrWhiteSpace(Username)
            && !string.IsNullOrWhiteSpace(Password);
    }

    private async Task LoginAsync()
    {
        try
        {
            IsBusy = true;

            if (IsDevMode)
            {
                var superAdminResult = await _superAdminAuthenticationService.LoginAsync(Username, Password);

                if (!superAdminResult.IsSuccess || superAdminResult.Value is null)
                {
                    _dialogService.ShowError(superAdminResult.Error ?? "Super Admin login failed.");
                    return;
                }

                _currentSessionService.SetUser(superAdminResult.Value);

                SuperAdminWindow superAdminWindow;
                try
                {
                    superAdminWindow = LoginSessionPolicy.Begin(
                        _userContext,
                        new CurrentUser
                        {
                            IsAuthenticated = true,
                            UserId = -1,
                            Username = superAdminResult.Value.Username,
                            RoleId = -1
                        },
                        () => _superAdminWindowFactory());
                }
                catch
                {
                    _currentSessionService.Clear();
                    throw;
                }

                System.Windows.Application.Current.MainWindow = superAdminWindow;
                superAdminWindow.Show();

                CloseCurrentLoginWindow();
                return;
            }

            if (IsDevMode)
            {
                var isValidSuperAdmin = EmbeddedSuperAdminCredentials.Validate(Username, Password);

                if (!isValidSuperAdmin)
                {
                    _dialogService.ShowError("Invalid Super Admin credentials.");
                    return;
                }

                _userContext.SetCurrentUser(new CurrentUser
                {
                    IsAuthenticated = true,
                    UserId = -1,
                    Username = Username.Trim(),
                    RoleId = -1
                });

                var superAdminWindow = _superAdminWindowFactory();

                System.Windows.Application.Current.MainWindow = superAdminWindow;
                superAdminWindow.Show();

                CloseCurrentLoginWindow();
                return;
            }

            var result = await _authenticationService.LoginAsync(Username, Password);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Login failed.");
                return;
            }

            // Refuse roles that have no window BEFORE any session state is created.
            if (LoginSessionPolicy.ResolveDestination(result.Value.RoleId) == LoginDestination.Unsupported)
            {
                _dialogService.ShowError(LoginSessionPolicy.UnsupportedRoleMessage);
                return;
            }

            _currentSessionService.SetUser(result.Value);

            Window targetWindow;
            try
            {
                // The authenticated context only survives if the destination window could be created.
                targetWindow = LoginSessionPolicy.Begin(
                    _userContext,
                    new CurrentUser
                    {
                        IsAuthenticated = true,
                        UserId = result.Value.Id,
                        Username = result.Value.Username,
                        RoleId = result.Value.RoleId
                    },
                    () => ResolveWindowByRole(result.Value.RoleId));
            }
            catch
            {
                _currentSessionService.Clear();
                throw;
            }

            System.Windows.Application.Current.MainWindow = targetWindow;
            targetWindow.Show();

            CloseCurrentLoginWindow();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Login failed unexpectedly",
                nameof(LoginAsync),
                new ExceptionLogContext
                {
                    MethodName = nameof(LoginAsync),
                    Username = Username
                }.Add("IsDevMode", IsDevMode));
            _dialogService.ShowError("Login failed unexpectedly. Please contact Super Admin.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Window ResolveWindowByRole(int roleId)
    {
        return roleId switch
        {
            2 => _adminWindowFactory(),
            3 => _auditWindowFactory(),
            4 => _operatorWindowFactory(),
            _ => throw new InvalidOperationException($"Unsupported role id: {roleId}")
        };
    }

    private static void CloseCurrentLoginWindow()
    {
        var loginWindow = System.Windows.Application.Current.Windows
            .OfType<LoginWindow>()
            .FirstOrDefault();

        loginWindow?.Close();
    }
}
