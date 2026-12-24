using TruckMate.Application.Common;

namespace TruckMate.Application.Features.Erp.Services;

public static class ErpAuthorizationPolicy
{
    public const int EmbeddedSuperAdminRoleId = -1;
    public const int SuperAdminRoleId = 1;
    public const int AdminRoleId = 2;
    public const int OperatorRoleId = 4;

    public static bool CanConfigure(CurrentUser user) =>
        user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId;

    public static bool CanSynchronizeMasterData(CurrentUser user) =>
        user.IsAuthenticated && user.RoleId is EmbeddedSuperAdminRoleId or SuperAdminRoleId or AdminRoleId or OperatorRoleId;
}
