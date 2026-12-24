using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Security;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.Security.Services;

public sealed class SuperAdminAuthenticationService : ISuperAdminAuthenticationService
{
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISuperAdminAccessStateRepository _accessStateRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly SuperAdminSettings _settings;

    public SuperAdminAuthenticationService(
        IPasswordHasher passwordHasher,
        ISuperAdminAccessStateRepository accessStateRepository,
        IUnitOfWork unitOfWork,
        SuperAdminSettings settings)
    {
        _passwordHasher = passwordHasher;
        _accessStateRepository = accessStateRepository;
        _unitOfWork = unitOfWork;
        _settings = settings;
    }

    public async Task<Result<UserDto>> LoginAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        var state = await _accessStateRepository.GetAsync(cancellationToken);
        if (state is null)
        {
            state = SuperAdminAccessState.Create();
            await _accessStateRepository.AddAsync(state, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        var utcNow = DateTime.UtcNow;

        if (state.IsLocked(utcNow))
        {
            return Result<UserDto>.Failure($"Super Admin login is locked until {state.LockedUntilUtc:yyyy-MM-dd HH:mm} UTC.");
        }

        var normalizedUser = username.Trim().ToUpperInvariant();
        var expectedUser = _settings.Username.Trim().ToUpperInvariant();

        var validUser = normalizedUser == expectedUser;
        var validPassword = _passwordHasher.Verify(password, _settings.PasswordHash);

        if (!validUser || !validPassword)
        {
            state.RegisterFailedAttempt(_settings.MaxFailedAttempts, _settings.LockoutHours, utcNow);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result<UserDto>.Failure("Invalid Super Admin credentials.");
        }

        state.Reset();
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<UserDto>.Success(new UserDto
        {
            Id = -1,
            Username = _settings.Username,
            RoleId = -1,
            IsActive = true
        });
    }
}