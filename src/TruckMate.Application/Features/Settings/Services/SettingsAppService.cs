using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Mappings;

namespace TruckMate.Application.Features.Settings.Services;

public sealed class SettingsAppService
{
    private readonly ICompanyProfileRepository _companyProfileRepository;
    private readonly IServiceToggleRepository _serviceToggleRepository;
    private readonly ICameraSettingRepository _cameraSettingRepository;
    private readonly IIndicatorSettingRepository _indicatorSettingRepository;

    public SettingsAppService(
        ICompanyProfileRepository companyProfileRepository,
        IServiceToggleRepository serviceToggleRepository,
        ICameraSettingRepository cameraSettingRepository,
        IIndicatorSettingRepository indicatorSettingRepository)
    {
        _companyProfileRepository = companyProfileRepository;
        _serviceToggleRepository = serviceToggleRepository;
        _cameraSettingRepository = cameraSettingRepository;
        _indicatorSettingRepository = indicatorSettingRepository;
    }

    public async Task<Result<CompanyProfileDto>> GetCompanyProfileAsync(CancellationToken cancellationToken = default)
    {
        var item = await _companyProfileRepository.GetAsync(cancellationToken);
        return item is null
            ? Result<CompanyProfileDto>.Failure("Company profile not found.")
            : Result<CompanyProfileDto>.Success(item.ToDto());
    }

    public async Task<Result<IReadOnlyCollection<ServiceToggleDto>>> GetServiceTogglesAsync(CancellationToken cancellationToken = default)
    {
        var items = await _serviceToggleRepository.GetAllAsync(cancellationToken);
        return Result<IReadOnlyCollection<ServiceToggleDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result<IReadOnlyCollection<CameraSettingDto>>> GetCameraSettingsAsync(CancellationToken cancellationToken = default)
    {
        var items = await _cameraSettingRepository.GetAllAsync(cancellationToken);
        return Result<IReadOnlyCollection<CameraSettingDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result<IndicatorSettingDto>> GetIndicatorSettingAsync(CancellationToken cancellationToken = default)
    {
        var item = await _indicatorSettingRepository.GetCurrentAsync(cancellationToken);
        return item is null
            ? Result<IndicatorSettingDto>.Failure("Indicator settings not found.")
            : Result<IndicatorSettingDto>.Success(item.ToDto());
    }
}
