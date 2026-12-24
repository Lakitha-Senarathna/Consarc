using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Domain.Entities;



public sealed class LicenseService
{
    private readonly ISystemLicenseRepository _repo;
    private readonly IMachineIdentifierProvider _machineProvider;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;

    public LicenseService(
        ISystemLicenseRepository repo,
        IMachineIdentifierProvider machineProvider,
        IUnitOfWork unitOfWork,
        IUserContext userContext)
    {
        _repo = repo;
        _machineProvider = machineProvider;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
    }

    public async Task<Result<SystemLicense>> GetAsync(CancellationToken cancellationToken = default)
    {
        var entity = await _repo.GetAsync(cancellationToken);

        return entity is null
            ? Result<SystemLicense>.Failure("No license found.")
            : Result<SystemLicense>.Success(entity);
    }

    public async Task<string> GetCurrentMachineUuidAsync(CancellationToken cancellationToken = default)
    {
        return await _machineProvider.GetMachineUuidAsync();
    }

    public async Task<Result> InitializeAsync(DateTime installedDateUtc, int durationMonths)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        try
        {
            var uuid = await _machineProvider.GetMachineUuidAsync();

            var existing = await _repo.GetAsync();

            if (existing is null)
            {
                var license = SystemLicense.Create(installedDateUtc, durationMonths, uuid);
                await _repo.AddAsync(license);
            }
            else
            {
                existing.Update(installedDateUtc, durationMonths, uuid);
            }

            // 🔥 THIS WAS MISSING
            await _unitOfWork.SaveChangesAsync();

            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }

    public async Task<Result> ValidateMachineAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var license = await _repo.GetAsync(cancellationToken);
            if (license is null)
                return Result.Failure("License not initialized.");

            var uuid = await _machineProvider.GetMachineUuidAsync();

            if (!license.IsMachineMatched(uuid))
                return Result.Failure("Machine not authorized.");

            if (license.IsExpired(DateTime.UtcNow))
                return Result.Failure("License expired.");

            if (!license.IsActive)
                return Result.Failure("License inactive.");

            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }
}