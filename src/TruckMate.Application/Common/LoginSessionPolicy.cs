using TruckMate.Application.Abstractions.Security;

namespace TruckMate.Application.Common;

public enum LoginDestination
{
    Unsupported = 0,
    Admin = 1,
    Auditor = 2,
    Operator = 3
}

/// <summary>
/// Rules for establishing an interactive session after a successful credential check. The normal login screen can only
/// open the Admin (2), Auditor (3) and Operator (4) windows; a stored SuperAdmin-role user (1) or any unknown role has
/// no window there (the Super Admin signs in through Super Admin mode), so it must be refused WITHOUT leaving an
/// authenticated session behind.
/// </summary>
public static class LoginSessionPolicy
{
    public const string UnsupportedRoleMessage =
        "This account cannot sign in from the standard login screen. Super Admin accounts use Super Admin mode; otherwise contact the Super Admin.";

    public static LoginDestination ResolveDestination(int roleId) => roleId switch
    {
        AccessPolicy.AdminRoleId => LoginDestination.Admin,
        3 => LoginDestination.Auditor,
        AccessPolicy.OperatorRoleId => LoginDestination.Operator,
        _ => LoginDestination.Unsupported
    };

    /// <summary>
    /// Sets the user context, then builds the destination. If building the destination fails the context is cleared
    /// again before the exception propagates, so a failed navigation never leaves the application authenticated.
    /// </summary>
    public static T Begin<T>(IUserContext userContext, CurrentUser user, Func<T> createDestination)
    {
        ArgumentNullException.ThrowIfNull(userContext);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(createDestination);

        userContext.SetCurrentUser(user);
        try
        {
            return createDestination();
        }
        catch
        {
            userContext.Clear();
            throw;
        }
    }
}
