using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Features.Settings.Services;

public sealed class CompanyProfileService
{
    private readonly ICompanyProfileRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserContext _userContext;

    public CompanyProfileService(
        ICompanyProfileRepository repository,
        IUnitOfWork unitOfWork,
        IUserContext userContext)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _userContext = userContext;
    }

    public async Task<CompanyProfileDto?> GetAsync(CancellationToken ct)
    {
        var entity = await _repository.GetAsync(ct);

        if (entity == null) return null;

        return new CompanyProfileDto
        {
            Id = entity.Id,
            Name = entity.Name,
            Address = entity.Address,
            Contact = entity.Contact,
            LogoPath = entity.LogoPath,
            HeaderText = entity.HeaderText,
            FooterText = entity.FooterText
        };
    }

    public async Task<Result> SaveAsync(CompanyProfileDto dto, CancellationToken ct)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        var existing = await _repository.GetAsync(ct);

        if (existing == null)
        {
            var entity = new CompanyProfile(
                dto.Name,
                dto.Address,
                dto.Contact,
                dto.LogoPath,
                dto.HeaderText,
                dto.FooterText
            );

            await _repository.AddAsync(entity, ct);
        }
        else
        {
            existing.Update(
                dto.Name,
                dto.Address,
                dto.Contact,
                dto.LogoPath,
                dto.HeaderText,
                dto.FooterText
            );
        }

        await _unitOfWork.SaveChangesAsync(ct);

        return Result.Success();
    }
}
