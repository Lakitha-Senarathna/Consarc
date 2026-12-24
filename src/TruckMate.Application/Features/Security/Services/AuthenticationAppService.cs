using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Security;
using TruckMate.Application.Mappings;

namespace TruckMate.Application.Features.Security.Services;

public sealed class AuthenticationAppService : IAuthenticationService
{
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISystemLicenseRepository _licenseRepository;

    public AuthenticationAppService(
        IUserRepository userRepository,
        IRoleRepository roleRepository,
        IPasswordHasher passwordHasher,
        ISystemLicenseRepository licenseRepository)
    {
        _userRepository = userRepository;
        _roleRepository = roleRepository;
        _passwordHasher = passwordHasher;
        _licenseRepository = licenseRepository;
    }

    public async Task<Result<UserDto>> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        var license = await _licenseRepository.GetAsync(cancellationToken);
        if (license is null || license.IsExpired(DateTime.UtcNow))
            return Result<UserDto>.Failure("System license expired. Contact Super Admin.");

        var user = await _userRepository.GetByUsernameAsync(username, cancellationToken);
        if (user is null)
            return Result<UserDto>.Failure("Invalid username or password.");

        if (!user.IsActive)
            return Result<UserDto>.Failure("User is inactive.");

        if (!_passwordHasher.Verify(password, user.PasswordHash))
            return Result<UserDto>.Failure("Invalid username or password.");

        var role = await _roleRepository.GetByIdAsync(user.RoleId, cancellationToken);
        if (role is null)
            return Result<UserDto>.Failure("User role not found.");

        return Result<UserDto>.Success(user.ToDto(role.RoleName));
    }

    public Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}