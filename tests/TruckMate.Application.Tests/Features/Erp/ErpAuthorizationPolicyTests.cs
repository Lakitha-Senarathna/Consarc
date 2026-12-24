using FluentAssertions;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.Services;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpAuthorizationPolicyTests
{
    [Theory]
    [InlineData(-1, true, true)]
    [InlineData(1, true, true)]
    [InlineData(2, false, true)]
    [InlineData(4, false, true)]
    public void RoleMatrix_EnforcesConfigurationAndSyncPermissions(
        int roleId,
        bool canConfigure,
        bool canSynchronize)
    {
        var user = new CurrentUser { IsAuthenticated = true, RoleId = roleId, UserId = roleId, Username = "test" };

        ErpAuthorizationPolicy.CanConfigure(user).Should().Be(canConfigure);
        ErpAuthorizationPolicy.CanSynchronizeMasterData(user).Should().Be(canSynchronize);
    }

    [Fact]
    public void AnonymousUser_IsDeniedRegardlessOfRoleId()
    {
        var user = new CurrentUser { IsAuthenticated = false, RoleId = -1 };

        ErpAuthorizationPolicy.CanConfigure(user).Should().BeFalse();
        ErpAuthorizationPolicy.CanSynchronizeMasterData(user).Should().BeFalse();
    }
}
