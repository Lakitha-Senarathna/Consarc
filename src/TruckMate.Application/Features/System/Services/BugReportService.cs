using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.System;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.System.Services;

public sealed class BugReportService
{
    private readonly IBugReportRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public BugReportService(
        IBugReportRepository repository,
        IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<IReadOnlyCollection<BugReportDto>>> SearchAsync(
        BugReportStatus? status,
        int? reportedByUserId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var items = await _repository.SearchAsync(status, reportedByUserId, cancellationToken);

            var result = items
                .OrderByDescending(x => x.ReportedAtUtc)
                .Select(x => new BugReportDto
                {
                    Id = x.Id,
                    ReportedByUserId = x.ReportedByUserId,
                    Title = x.Title,
                    Description = x.Description,
                    Notes = x.Notes,
                    Status = x.Status,
                    ReportedAtUtc = x.ReportedAtUtc
                })
                .ToList();

            return Result<IReadOnlyCollection<BugReportDto>>.Success(result);
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyCollection<BugReportDto>>.Failure(ex.Message);
        }
    }

    public async Task<Result> CreateAsync(
        int reportedByUserId,
        string title,
        string description,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = new BugReport(
                reportedByUserId,
                title,
                description,
                notes,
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

    public async Task<Result> UpdateStatusAsync(
        long id,
        BugReportStatus status,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
                return Result.Failure("Bug report not found.");

            entity.UpdateStatus(status, notes);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex.Message);
        }
    }
}