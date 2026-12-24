using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.System;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.System.Services;

public sealed class SystemErrorReportService
{
    private readonly ISystemErrorReportRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public SystemErrorReportService(
        ISystemErrorReportRepository repository,
        IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<IReadOnlyCollection<SystemErrorReportDto>>> SearchAsync(
        ErrorSeverity? severity,
        bool? isResolved,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await _repository.SearchAsync(severity, isResolved, cancellationToken);

            var result = items
                .OrderByDescending(x => x.OccurredAtUtc)
                .Select(x => new SystemErrorReportDto
                {
                    Id = x.Id,
                    Title = x.Title,
                    Message = x.Message,
                    StackTrace = x.StackTrace,
                    Source = x.Source,
                    Severity = x.Severity,
                    IsResolved = x.IsResolved,
                    OccurredAtUtc = x.OccurredAtUtc
                })
                .ToList();

            return Result<IReadOnlyCollection<SystemErrorReportDto>>.Success(result);
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyCollection<SystemErrorReportDto>>.Failure(ex.Message);
        }
    }

    public async Task<Result> CreateAsync(
        string title,
        string message,
        string? stackTrace,
        string? source,
        ErrorSeverity severity,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = new SystemErrorReport(
                title,
                message,
                stackTrace,
                source,
                severity,
                DateTime.UtcNow);

            await _repository.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }

    public async Task<Result> SetResolvedAsync(
        long id,
        bool isResolved,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
                return Result.Failure("System error report not found.");

            if (isResolved)
                entity.MarkResolved();
            else
                entity.Reopen();

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }
}