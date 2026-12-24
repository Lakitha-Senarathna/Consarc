using TruckMate.Application.Common;

namespace TruckMate.Application.Abstractions.Security;

public interface IUserContext
{
    CurrentUser GetCurrentUser();
    void SetCurrentUser(CurrentUser user);
    void Clear();
}