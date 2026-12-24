using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;

namespace TruckMate.Application.Tests.Common;

public sealed class LoginSessionPolicyTests
{
    [Theory]
    [InlineData(2, LoginDestination.Admin)]
    [InlineData(3, LoginDestination.Auditor)]
    [InlineData(4, LoginDestination.Operator)]
    [InlineData(1, LoginDestination.Unsupported)]
    [InlineData(0, LoginDestination.Unsupported)]
    [InlineData(-1, LoginDestination.Unsupported)]
    [InlineData(99, LoginDestination.Unsupported)]
    public void ResolveDestination_OnlyKnownWindowRolesAreSupported(int roleId, LoginDestination expected)
    {
        LoginSessionPolicy.ResolveDestination(roleId).Should().Be(expected);
    }

    [Fact]
    public void Begin_WhenTheDestinationCannotBeCreated_ClearsTheAuthenticatedContext_AndRethrows()
    {
        var context = new Mock<IUserContext>();
        var user = new CurrentUser { IsAuthenticated = true, UserId = 7, Username = "super", RoleId = 1 };

        Action act = () => LoginSessionPolicy.Begin<object>(
            context.Object, user, () => throw new InvalidOperationException("Unsupported role id: 1"));

        act.Should().Throw<InvalidOperationException>();
        context.Verify(x => x.SetCurrentUser(user), Times.Once);
        context.Verify(x => x.Clear(), Times.Once);
    }

    [Fact]
    public void Begin_WhenTheDestinationIsCreated_KeepsTheAuthenticatedContext()
    {
        var context = new Mock<IUserContext>();
        var user = new CurrentUser { IsAuthenticated = true, UserId = 4, Username = "op", RoleId = 4 };
        var destination = new object();

        var created = LoginSessionPolicy.Begin(context.Object, user, () => destination);

        created.Should().BeSameAs(destination);
        context.Verify(x => x.SetCurrentUser(user), Times.Once);
        context.Verify(x => x.Clear(), Times.Never);
    }
}
