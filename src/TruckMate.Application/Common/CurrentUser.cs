namespace TruckMate.Application.Common;

public sealed class CurrentUser
{
    public int UserId { get; init; }
    public string Username { get; init; } = string.Empty;
    public int RoleId { get; init; }
    public bool IsAuthenticated { get; init; }

    public static CurrentUser Anonymous => new()
    {
        UserId = 0,
        Username = string.Empty,
        RoleId = 0,
        IsAuthenticated = false
    };
}