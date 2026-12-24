using TruckMate.Application.Abstractions.Security;

namespace TruckMate.Application.Common;

/// <summary>
/// Application-layer role checks shared by services that previously relied on the WPF views hiding
/// their screens. Role ids follow <c>RoleType</c> (1 SuperAdmin, 2 Admin, 3 Auditor, 4 Operator) plus the
/// embedded super admin (-1), exactly as <c>ErpAuthorizationPolicy</c> and <c>BagManagementService</c> use them.
/// UI visibility is a convenience; these checks are the enforcement.
/// </summary>
public static class AccessPolicy
{
    public const int EmbeddedSuperAdminRoleId = -1;
    public const int SuperAdminRoleId = 1;
    public const int AdminRoleId = 2;
    public const int AuditorRoleId = 3;
    public const int OperatorRoleId = 4;

    public const string NotAuthenticatedMessage = "User is not authenticated.";
    public const string SuperAdminOnlyMessage = "Only Super Admin users can perform this action.";
    public const string AdminOrSuperAdminMessage = "Only Admin or Super Admin users can perform this action.";
    public const string OperationalUserMessage = "Your role is not permitted to perform weighing operations.";

    public static bool IsSuperAdmin(CurrentUser user) =>
        user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId;

    public static bool IsAdminOrAbove(CurrentUser user) =>
        user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId or AdminRoleId;

    public static Result RequireAuthenticated(IUserContext userContext)
    {
        return userContext.GetCurrentUser().IsAuthenticated
            ? Result.Success()
            : Result.Failure(NotAuthenticatedMessage);
    }

    public static Result RequireSuperAdmin(IUserContext userContext)
    {
        var user = userContext.GetCurrentUser();
        if (!user.IsAuthenticated)
            return Result.Failure(NotAuthenticatedMessage);

        return IsSuperAdmin(user) ? Result.Success() : Result.Failure(SuperAdminOnlyMessage);
    }

    public static Result RequireAdminOrAbove(IUserContext userContext)
    {
        var user = userContext.GetCurrentUser();
        if (!user.IsAuthenticated)
            return Result.Failure(NotAuthenticatedMessage);

        return IsAdminOrAbove(user) ? Result.Success() : Result.Failure(AdminOrSuperAdminMessage);
    }

    /// <summary>
    /// Roles that may record weighings: Operator, Admin and Super Admin (including the embedded Super Admin).
    /// The Auditor role is read-only and is deliberately excluded.
    /// </summary>
    public static bool IsOperationalUser(CurrentUser user) =>
        user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId or AdminRoleId or OperatorRoleId;

    public static Result RequireOperationalUser(IUserContext userContext)
    {
        var user = userContext.GetCurrentUser();
        if (!user.IsAuthenticated)
            return Result.Failure(NotAuthenticatedMessage);

        return IsOperationalUser(user) ? Result.Success() : Result.Failure(OperationalUserMessage);
    }
}
