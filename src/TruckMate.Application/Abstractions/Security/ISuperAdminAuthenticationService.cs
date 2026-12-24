using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Security;

namespace TruckMate.Application.Abstractions.Security;

public interface ISuperAdminAuthenticationService
{
    Task<Result<UserDto>> LoginAsync(string username, string password, CancellationToken cancellationToken = default);
}