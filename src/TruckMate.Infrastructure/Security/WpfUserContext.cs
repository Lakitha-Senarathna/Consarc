using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;

namespace TruckMate.Infrastructure.Security;

public sealed class WpfUserContext : IUserContext
{
    private CurrentUser _currentUser = CurrentUser.Anonymous;

    public CurrentUser GetCurrentUser() => _currentUser;

    public void SetCurrentUser(CurrentUser user)
    {
        _currentUser = user ?? CurrentUser.Anonymous;
    }

    public void Clear()
    {
        _currentUser = CurrentUser.Anonymous;
    }
}


//using TruckMate.Application.Abstractions.Security;
//using TruckMate.Application.Common;

//namespace TruckMate.Infrastructure.Security;

//public sealed class WpfUserContext : IUserContext
//{
//    private CurrentUser _currentUser = new()
//    {
//        UserId = 0,
//        Username = string.Empty,
//        RoleId = 0,
//        IsAuthenticated = false
//    };

//    public CurrentUser GetCurrentUser()
//    {
//        return _currentUser;
//    }

//    public void SetCurrentUser(CurrentUser user)
//    {
//        _currentUser = user ?? new CurrentUser
//        {
//            UserId = 0,
//            Username = string.Empty,
//            RoleId = 0,
//            IsAuthenticated = false
//        };
//    }

//    public void Clear()
//    {
//        _currentUser = new CurrentUser
//        {
//            UserId = 0,
//            Username = string.Empty,
//            RoleId = 0,
//            IsAuthenticated = false
//        };
//    }
//}