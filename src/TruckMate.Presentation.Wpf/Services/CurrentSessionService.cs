using TruckMate.Application.DTOs.Security;

namespace TruckMate.Presentation.Wpf.Services;

public sealed class CurrentSessionService
{
    public UserDto? CurrentUser { get; private set; }

    public bool IsLoggedIn => CurrentUser is not null;

    public void SetUser(UserDto user)
    {
        CurrentUser = user ?? throw new ArgumentNullException(nameof(user));
    }

    public void Clear()
    {
        CurrentUser = null;
    }
}