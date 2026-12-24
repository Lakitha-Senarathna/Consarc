using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Security;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.Security.Services;

public sealed class UserManagementService
{
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;

    public UserManagementService(
        IUserRepository userRepository,
        IRoleRepository roleRepository,
        IPasswordHasher passwordHasher,
        IUnitOfWork unitOfWork,
        IUserContext userContext)
    {
        _userRepository = userRepository;
        _roleRepository = roleRepository;
        _passwordHasher = passwordHasher;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
    }

    // Super Admin manages every account. Admin may only create and manage Operator accounts, and may
    // never assign or modify a higher role. Everyone else is refused.
    private Result EnsureCanManage(int? targetCurrentRoleId, int? targetNewRoleId)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        if (AccessPolicy.IsSuperAdmin(_userContext.GetCurrentUser()))
            return Result.Success();

        if (targetCurrentRoleId.HasValue && targetCurrentRoleId.Value != AccessPolicy.OperatorRoleId)
            return Result.Failure("Admin users can only manage Operator accounts.");

        if (targetNewRoleId.HasValue && targetNewRoleId.Value != AccessPolicy.OperatorRoleId)
            return Result.Failure("Admin users can only assign the Operator role.");

        return Result.Success();
    }

    public async Task<Result<IReadOnlyCollection<UserManagementDto>>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return Result<IReadOnlyCollection<UserManagementDto>>.Failure(access.Error!);

        var users = await _userRepository.GetAllAsync(cancellationToken);
        var roles = await _roleRepository.GetAllAsync(cancellationToken);

        var result = users
            .OrderBy(x => x.Username)
            .Select(user =>
            {
                var roleName = roles.FirstOrDefault(r => r.Id == user.RoleId)?.RoleName ?? "Unknown";

                return new UserManagementDto
                {
                    Id = user.Id,
                    Username = user.Username,
                    RoleId = user.RoleId,
                    RoleName = roleName,
                    IsActive = user.IsActive
                };
            })
            .ToList();

        return Result<IReadOnlyCollection<UserManagementDto>>.Success(result);
    }

    public async Task<Result> CreateAsync(
        string username,
        string password,
        int roleId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        var access = EnsureCanManage(targetCurrentRoleId: null, targetNewRoleId: roleId);
        if (!access.IsSuccess)
            return access;

        var existing = await _userRepository.GetByUsernameAsync(username, cancellationToken);
        if (existing is not null)
            return Result.Failure("Username already exists.");

        var role = await _roleRepository.GetByIdAsync(roleId, cancellationToken);
        if (role is null)
            return Result.Failure("Role not found.");

        var passwordHash = _passwordHasher.Hash(password);
        var user = new User(username, passwordHash, roleId, isActive);

        await _userRepository.AddAsync(user, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result> UpdateAsync(
        int userId,
        int roleId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        var authentication = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!authentication.IsSuccess)
            return authentication;

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            return Result.Failure("User not found.");

        var access = EnsureCanManage(targetCurrentRoleId: user.RoleId, targetNewRoleId: roleId);
        if (!access.IsSuccess)
            return access;

        var role = await _roleRepository.GetByIdAsync(roleId, cancellationToken);
        if (role is null)
            return Result.Failure("Role not found.");

        user.ChangeRole(roleId);

        if (isActive)
            user.Activate();
        else
            user.Deactivate();

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(
        int userId,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var authentication = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!authentication.IsSuccess)
            return authentication;

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            return Result.Failure("User not found.");

        var access = EnsureCanManage(targetCurrentRoleId: user.RoleId, targetNewRoleId: null);
        if (!access.IsSuccess)
            return access;

        user.ChangePassword(_passwordHasher.Hash(newPassword));
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result<IReadOnlyCollection<RoleDto>>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return Result<IReadOnlyCollection<RoleDto>>.Failure(access.Error!);

        var roles = await _roleRepository.GetAllAsync(cancellationToken);

        var result = roles
            .OrderBy(x => x.RoleName)
            .Select(x => new RoleDto
            {
                Id = x.Id,
                RoleName = x.RoleName
            })
            .ToList();

        return Result<IReadOnlyCollection<RoleDto>>.Success(result);
    }
}