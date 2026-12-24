using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Bags;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.Bags.Services;

public sealed class BagManagementService : IBagManagementService
{
    private const string PermissionError = "Only Admin and Super Admin can manage bags.";
    private const int EmbeddedSuperAdminRoleId = -1;
    private const int SuperAdminRoleId = 1;
    private const int AdminRoleId = 2;

    private readonly IBagRepository _bagRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;
    private readonly IExceptionLogger _exceptionLogger;

    public BagManagementService(
        IBagRepository bagRepository,
        IAuditTrailRepository auditTrailRepository,
        IUnitOfWork unitOfWork,
        IUserContext userContext,
        IExceptionLogger exceptionLogger)
    {
        _bagRepository = bagRepository;
        _auditTrailRepository = auditTrailRepository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
        _exceptionLogger = exceptionLogger;
    }

    public async Task<Result<IReadOnlyCollection<BagListItemDto>>> SearchAsync(
        string? searchText,
        bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return Result<IReadOnlyCollection<BagListItemDto>>.Failure(permission.Error!);

        try
        {
            var bags = await _bagRepository.SearchAsync(searchText, includeInactive, cancellationToken);
            var usedIds = await _bagRepository.GetUsedBagIdsAsync(cancellationToken);
            return Result<IReadOnlyCollection<BagListItemDto>>.Success(
                bags.Select(x => ToListItemDto(x, usedIds.Contains(x.Id))).ToList());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogFailureAsync(ex, nameof(SearchAsync), null, searchText);
            return Result<IReadOnlyCollection<BagListItemDto>>.Failure("Bags could not be loaded. The error was logged.");
        }
    }

    public async Task<Result<BagDetailsDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return Result<BagDetailsDto>.Failure(permission.Error!);

        try
        {
            var bag = await _bagRepository.GetByIdAsync(id, cancellationToken);
            if (bag is null)
                return Result<BagDetailsDto>.Failure("Bag not found.");

            var isUsed = await _bagRepository.IsUsedInTransactionsAsync(id, cancellationToken);
            return Result<BagDetailsDto>.Success(ToDetailsDto(bag, isUsed));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogFailureAsync(ex, nameof(GetByIdAsync), id, null);
            return Result<BagDetailsDto>.Failure("Bag details could not be loaded. The error was logged.");
        }
    }

    public async Task<Result<BagDetailsDto?>> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return Result<BagDetailsDto?>.Failure(permission.Error!);

        try
        {
            var bag = await _bagRepository.GetActiveAsync(cancellationToken);
            if (bag is null)
                return Result<BagDetailsDto?>.Success(null);

            var isUsed = await _bagRepository.IsUsedInTransactionsAsync(bag.Id, cancellationToken);
            return Result<BagDetailsDto?>.Success(ToDetailsDto(bag, isUsed));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogFailureAsync(ex, nameof(GetActiveAsync), null, null);
            return Result<BagDetailsDto?>.Failure("Active bag could not be loaded. The error was logged.");
        }
    }

    public async Task<Result<BagDetailsDto>> CreateAsync(
        CreateBagRequest request,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return Result<BagDetailsDto>.Failure(permission.Error!);

        try
        {
            var code = NormalizeCode(request.Code);
            var name = NormalizeName(request.Name);
            var weight = ValidateUnitWeightGrams(request.UnitWeightGrams);

            if (await _bagRepository.ExistsWithNormalizedCodeAsync(code.ToUpperInvariant(), null, cancellationToken))
                return Result<BagDetailsDto>.Failure("A bag with this code already exists.");

            var bag = Bag.Create(code, name, weight, false);

            if (request.ActivateAfterCreate)
            {
                await _unitOfWork.ExecuteInTransactionAsync(async txToken =>
                {
                    await _bagRepository.AddAsync(bag, txToken);
                    await AddAuditAsync("CreateBag", $"Bag {bag.Code} was created.", null, Describe(bag), txToken);
                    await _unitOfWork.SaveChangesAsync(txToken);

                    bag.Activate();
                    await AddAuditAsync("ActivateBag", $"Bag {bag.Code} was activated.", null, Describe(bag), txToken);
                }, cancellationToken);
            }
            else
            {
                await _bagRepository.AddAsync(bag, cancellationToken);
                await AddAuditAsync("CreateBag", $"Bag {bag.Code} was created.", null, Describe(bag), cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return Result<BagDetailsDto>.Success(ToDetailsDto(bag, false));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsFriendlyValidationException(ex))
        {
            _unitOfWork.ClearChanges();
            return Result<BagDetailsDto>.Failure(ex.Message);
        }
        catch (Exception ex) when (IsUniqueConstraintException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(CreateAsync), null, request.Code);
            return Result<BagDetailsDto>.Failure("A bag with this code already exists.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(CreateAsync), null, request.Code);
            return Result<BagDetailsDto>.Failure("Bag could not be created. The error was logged.");
        }
    }

    public async Task<Result> UpdateAsync(
        UpdateBagRequest request,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            var bag = await _bagRepository.GetByIdAsync(request.Id, cancellationToken);
            if (bag is null)
                return Result.Failure("Bag not found.");

            var stale = EnsureFreshRowVersion(bag, request.RowVersion);
            if (!stale.IsSuccess)
                return stale;

            var code = NormalizeCode(request.Code);
            var name = NormalizeName(request.Name);
            var weight = ValidateUnitWeightGrams(request.UnitWeightGrams);

            if (bag.IsActive &&
                (!string.Equals(bag.Code, code, StringComparison.Ordinal) || bag.UnitWeightGrams != weight))
            {
                return Result.Failure("Active bag code and unit weight cannot be changed. Deactivate it first.");
            }

            if (await _bagRepository.ExistsWithNormalizedCodeAsync(code.ToUpperInvariant(), request.Id, cancellationToken))
                return Result.Failure("A bag with this code already exists.");

            var oldValue = Describe(bag);
            bag.Update(code, name, weight);
            await AddAuditAsync("UpdateBag", $"Bag {bag.Code} was updated.", oldValue, Describe(bag), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsFriendlyValidationException(ex))
        {
            _unitOfWork.ClearChanges();
            return Result.Failure(ex.Message);
        }
        catch (Exception ex) when (IsConcurrencyException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(UpdateAsync), request.Id, request.Code);
            return Result.Failure("This bag was changed by another user. Refresh and try again.");
        }
        catch (Exception ex) when (IsUniqueConstraintException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(UpdateAsync), request.Id, request.Code);
            return Result.Failure("A bag with this code already exists.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(UpdateAsync), request.Id, request.Code);
            return Result.Failure("Bag could not be updated. The error was logged.");
        }
    }

    public async Task<Result> ActivateAsync(
        int id,
        byte[] rowVersion,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async txToken =>
            {
                var bag = await _bagRepository.GetByIdAsync(id, txToken);
                if (bag is null)
                    throw new BagOperationException("Bag not found.");

                var stale = EnsureFreshRowVersion(bag, rowVersion);
                if (!stale.IsSuccess)
                    throw new BagOperationException(stale.Error!);

                if (bag.IsActive)
                    return;

                var oldValue = Describe(bag);
                bag.Activate();
                await AddAuditAsync("ActivateBag", $"Bag {bag.Code} was activated.", oldValue, Describe(bag), txToken);
            }, cancellationToken);

            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (BagOperationException ex)
        {
            _unitOfWork.ClearChanges();
            return Result.Failure(ex.Message);
        }
        catch (Exception ex) when (IsConcurrencyException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(ActivateAsync), id, null);
            return Result.Failure("This bag was changed by another user. Refresh and try again.");
        }
        catch (Exception ex) when (IsUniqueConstraintException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(ActivateAsync), id, null);
            return Result.Failure("This Bag Type conflicts with an existing record. Refresh and try again.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(ActivateAsync), id, null);
            return Result.Failure("Bag could not be activated. The error was logged.");
        }
    }

    public async Task<Result> DeactivateAsync(
        int id,
        byte[] rowVersion,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            var bag = await _bagRepository.GetByIdAsync(id, cancellationToken);
            if (bag is null)
                return Result.Failure("Bag not found.");

            var stale = EnsureFreshRowVersion(bag, rowVersion);
            if (!stale.IsSuccess)
                return stale;

            if (!bag.IsActive)
                return Result.Success();

            var oldValue = Describe(bag);
            bag.Deactivate();
            await AddAuditAsync("DeactivateBag", $"Bag {bag.Code} was deactivated.", oldValue, Describe(bag), cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsConcurrencyException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(DeactivateAsync), id, null);
            return Result.Failure("This bag was changed by another user. Refresh and try again.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(DeactivateAsync), id, null);
            return Result.Failure("Bag could not be deactivated. The error was logged.");
        }
    }

    public async Task<Result> DeleteUnusedInactiveAsync(
        int id,
        byte[] rowVersion,
        CancellationToken cancellationToken = default)
    {
        var permission = EnsureAdminOrSuperAdmin();
        if (!permission.IsSuccess)
            return permission;

        try
        {
            var bag = await _bagRepository.GetByIdAsync(id, cancellationToken);
            if (bag is null)
                return Result.Failure("Bag not found.");

            var stale = EnsureFreshRowVersion(bag, rowVersion);
            if (!stale.IsSuccess)
                return stale;

            if (bag.IsActive)
                return Result.Failure("Active bags cannot be deleted. Deactivate it first.");

            if (await _bagRepository.IsUsedInTransactionsAsync(id, cancellationToken))
                return Result.Failure("This bag has been used in transactions and cannot be deleted.");

            var oldValue = Describe(bag);
            _bagRepository.Remove(bag);
            await AddAuditAsync("DeleteBag", $"Unused inactive bag {bag.Code} was deleted.", oldValue, null, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsConcurrencyException(ex))
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(DeleteUnusedInactiveAsync), id, null);
            return Result.Failure("This bag was changed by another user. Refresh and try again.");
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogFailureAsync(ex, nameof(DeleteUnusedInactiveAsync), id, null);
            return Result.Failure("Bag could not be deleted. The error was logged.");
        }
    }

    private Result EnsureAdminOrSuperAdmin()
    {
        var user = _userContext.GetCurrentUser();
        if (!user.IsAuthenticated)
            return Result.Failure(PermissionError);

        if (user.RoleId == EmbeddedSuperAdminRoleId ||
            user.RoleId == SuperAdminRoleId ||
            user.RoleId == AdminRoleId)
        {
            return Result.Success();
        }

        return Result.Failure(PermissionError);
    }

    private static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Bag code is required.", nameof(code));

        return code.Trim();
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Bag name is required.", nameof(name));

        return name.Trim();
    }

    private static decimal ValidateUnitWeightGrams(decimal unitWeightGrams)
    {
        if (unitWeightGrams <= 0)
            throw new ArgumentOutOfRangeException(nameof(unitWeightGrams), "Bag unit weight must be greater than zero.");

        if (decimal.Round(unitWeightGrams, 3) != unitWeightGrams)
            throw new ArgumentOutOfRangeException(nameof(unitWeightGrams), "Bag unit weight can have at most 3 decimal places.");

        return unitWeightGrams;
    }

    private static Result EnsureFreshRowVersion(Bag bag, byte[] rowVersion)
    {
        if (bag.RowVersion.Length > 0 &&
            rowVersion.Length > 0 &&
            !bag.RowVersion.SequenceEqual(rowVersion))
        {
            return Result.Failure("This bag was changed by another user. Refresh and try again.");
        }

        return Result.Success();
    }

    private async Task AddAuditAsync(
        string actionType,
        string description,
        string? oldValue,
        string? newValue,
        CancellationToken cancellationToken)
    {
        var user = _userContext.GetCurrentUser();
        var audit = new AuditTrail(
            user.UserId > 0 ? user.UserId : null,
            actionType,
            description,
            oldValue,
            newValue);

        await _auditTrailRepository.AddAsync(audit, cancellationToken);
    }

    private async Task LogFailureAsync(Exception exception, string methodName, int? id, string? value)
    {
        try
        {
            await _exceptionLogger.LogAsync(
                exception,
                "Bag management action failed",
                methodName,
                new ExceptionLogContext { MethodName = methodName }
                    .Add("BagId", id)
                    .Add("Value", value),
                CancellationToken.None);
        }
        catch
        {
            global::System.Diagnostics.Trace.TraceError(exception.ToString());
        }
    }

    private static BagListItemDto ToListItemDto(Bag bag, bool isUsed)
    {
        return new BagListItemDto
        {
            Id = bag.Id,
            Code = bag.Code,
            Name = bag.Name,
            UnitWeightGrams = bag.UnitWeightGrams,
            IsActive = bag.IsActive,
            IsUsedInTransactions = isUsed,
            CreatedAtUtc = bag.CreatedAtUtc,
            CreatedBy = bag.CreatedBy,
            LastModifiedAtUtc = bag.LastModifiedAtUtc,
            LastModifiedBy = bag.LastModifiedBy,
            RowVersion = bag.RowVersion
        };
    }

    private static BagDetailsDto ToDetailsDto(Bag bag, bool isUsed)
    {
        return new BagDetailsDto
        {
            Id = bag.Id,
            Code = bag.Code,
            Name = bag.Name,
            UnitWeightGrams = bag.UnitWeightGrams,
            IsActive = bag.IsActive,
            IsUsedInTransactions = isUsed,
            CreatedAtUtc = bag.CreatedAtUtc,
            CreatedBy = bag.CreatedBy,
            LastModifiedAtUtc = bag.LastModifiedAtUtc,
            LastModifiedBy = bag.LastModifiedBy,
            RowVersion = bag.RowVersion
        };
    }

    private static string Describe(Bag bag)
    {
        return $"Id={bag.Id}; Code={bag.Code}; Name={bag.Name}; UnitWeightGrams={bag.UnitWeightGrams:0.###}; IsActive={bag.IsActive}";
    }

    private static bool IsFriendlyValidationException(Exception exception)
    {
        return exception is ArgumentException or ArgumentOutOfRangeException;
    }

    private static bool IsConcurrencyException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.GetType().Name.Contains("Concurrency", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("concurrency", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUniqueConstraintException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("UX_Bags_NormalizedCode", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("UX_Bags_OnlyOneActive", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("unique", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class BagOperationException : Exception
    {
        public BagOperationException(string message)
            : base(message)
        {
        }
    }
}
