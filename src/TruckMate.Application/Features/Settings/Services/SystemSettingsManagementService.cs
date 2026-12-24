using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Settings.Services;

public sealed class SystemSettingsManagementService
{
    private static readonly IReadOnlyDictionary<FeatureToggleType, bool> RequiredFeatureToggleDefaults =
        Enum.GetValues<FeatureToggleType>().ToDictionary(feature => feature, _ => false);

    private readonly IServiceToggleRepository _serviceToggleRepository;
    private readonly IIndicatorSettingRepository _indicatorSettingRepository;
    private readonly ICameraSettingRepository _cameraSettingRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPrinterSettingRepository _printerSettingRepository;
    private readonly IPrinterDiscoveryService _printerDiscoveryService;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly IIndicatorAgent _indicatorAgent;
    private readonly IUserContext _userContext;

    public SystemSettingsManagementService(
        IServiceToggleRepository serviceToggleRepository,
        IIndicatorSettingRepository indicatorSettingRepository,
        ICameraSettingRepository cameraSettingRepository,
        IPrinterSettingRepository printerSettingRepository,
        IPrinterDiscoveryService printerDiscoveryService,
        IUnitOfWork unitOfWork,
        IExceptionLogger exceptionLogger,
        IIndicatorAgent indicatorAgent,
        IUserContext userContext)
    {
        _serviceToggleRepository = serviceToggleRepository;
        _indicatorSettingRepository = indicatorSettingRepository;
        _cameraSettingRepository = cameraSettingRepository;
        _unitOfWork = unitOfWork;
        _printerSettingRepository = printerSettingRepository;
        _printerDiscoveryService = printerDiscoveryService;
        _exceptionLogger = exceptionLogger;
        _indicatorAgent = indicatorAgent;
        _userContext = userContext;
    }

    public async Task<Result<IReadOnlyCollection<ServiceToggleDto>>> GetFeatureTogglesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureRequiredFeatureTogglesAsync(cancellationToken);

        var items = await _serviceToggleRepository.GetAllAsync(cancellationToken);
        return Result<IReadOnlyCollection<ServiceToggleDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result> EnsureRequiredFeatureTogglesAsync(CancellationToken cancellationToken = default)
    {
        var items = await _serviceToggleRepository.GetAllAsync(cancellationToken);
        var existing = items.Select(x => x.Feature).ToHashSet();
        var missing = RequiredFeatureToggleDefaults
            .Where(x => !existing.Contains(x.Key))
            .ToArray();

        if (missing.Length == 0)
            return Result.Success();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var (feature, defaultValue) in missing)
            {
                await _serviceToggleRepository.AddAsync(new ServiceToggle(feature, defaultValue), ct);
            }
        }, cancellationToken);

        var warning = "Missing feature toggles were seeded with explicit disabled defaults: " +
            string.Join(", ", missing.Select(x => x.Key));

        await _exceptionLogger.LogAsync(
            new InvalidOperationException(warning),
            "Feature toggle seed repair",
            nameof(EnsureRequiredFeatureTogglesAsync),
            new ExceptionLogContext { MethodName = nameof(EnsureRequiredFeatureTogglesAsync) },
            cancellationToken);

        return Result.Success(warning);
    }

    public async Task<Result> SaveFeatureToggleAsync(
        FeatureToggleType feature,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        return await SaveFeatureTogglesAsync(
            new[] { new ServiceToggleDto { Feature = feature, IsEnabled = isEnabled } },
            cancellationToken);
    }

    public async Task<Result> SaveFeatureTogglesAsync(
        IReadOnlyCollection<ServiceToggleDto> toggles,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        if (toggles.Count == 0)
            return Result.Failure("At least one feature toggle is required.");

        var duplicateFeatures = toggles
            .GroupBy(x => x.Feature)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToArray();

        if (duplicateFeatures.Length > 0)
            return Result.Failure("Duplicate feature toggles were submitted: " + string.Join(", ", duplicateFeatures));

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var dto in toggles)
            {
                var toggle = await _serviceToggleRepository.GetByFeatureAsync(dto.Feature, ct);
                if (toggle is null)
                {
                    await _serviceToggleRepository.AddAsync(new ServiceToggle(dto.Feature, dto.IsEnabled), ct);
                }
                else
                {
                    toggle.SetEnabled(dto.IsEnabled);
                }
            }

            foreach (var (requiredFeature, defaultValue) in RequiredFeatureToggleDefaults)
            {
                if (toggles.Any(x => x.Feature == requiredFeature))
                    continue;

                var toggle = await _serviceToggleRepository.GetByFeatureAsync(requiredFeature, ct);
                if (toggle is null)
                    await _serviceToggleRepository.AddAsync(new ServiceToggle(requiredFeature, defaultValue), ct);
            }
        }, cancellationToken);

        return Result.Success();
    }

    public async Task<Result<IndicatorSettingDto>> GetIndicatorAsync(CancellationToken cancellationToken = default)
    {
        var item = await _indicatorSettingRepository.GetCurrentAsync(cancellationToken);
        if (item is null)
            return Result<IndicatorSettingDto>.Failure("Indicator settings are missing. Configure indicator settings before using indicator-dependent flows.");

        return Result<IndicatorSettingDto>.Success(item.ToDto());
    }

    public async Task<Result> SaveIndicatorAsync(
        IndicatorSettingDto dto,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var indicatorSetting = await _indicatorSettingRepository.GetCurrentAsync(ct);

            if (indicatorSetting is null)
            {
                indicatorSetting = new IndicatorSetting(
                    dto.IsEnabled,
                    dto.IndicatorType,
                    dto.CommunicationMode,
                    dto.ProtocolProfile,
                    dto.SerialPortName,
                    dto.BaudRate,
                    dto.Parity,
                    dto.DataBits,
                    dto.StopBits,
                    dto.IpAddress,
                    dto.Port,
                    dto.StableHoldMilliseconds,
                    dto.ReadTimeoutMilliseconds,
                    dto.MaxReadingAgeMilliseconds,
                    dto.ReconnectDelayMilliseconds,
                    dto.MinAllowedWeight,
                    dto.MaxAllowedWeight,
                    dto.EnableRawLogging);

                await _indicatorSettingRepository.AddAsync(indicatorSetting, ct);
            }
            else
            {
                indicatorSetting.Update(
                    dto.IsEnabled,
                    dto.IndicatorType,
                    dto.CommunicationMode,
                    dto.ProtocolProfile,
                    dto.SerialPortName,
                    dto.BaudRate,
                    dto.Parity,
                    dto.DataBits,
                    dto.StopBits,
                    dto.IpAddress,
                    dto.Port,
                    dto.StableHoldMilliseconds,
                    dto.ReadTimeoutMilliseconds,
                    dto.MaxReadingAgeMilliseconds,
                    dto.ReconnectDelayMilliseconds,
                    dto.MinAllowedWeight,
                    dto.MaxAllowedWeight,
                    dto.EnableRawLogging);
            }
        }, cancellationToken);

        try
        {
            await _indicatorAgent.ReloadAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            await _exceptionLogger.LogAsync(
                ex,
                "Indicator settings saved but runtime reload failed",
                nameof(SaveIndicatorAsync),
                new ExceptionLogContext { MethodName = nameof(SaveIndicatorAsync) },
                cancellationToken);

            return Result.Success("Indicator settings were saved, but the running indicator agent could not reload. The error was logged for Super Admin review.");
        }

        return Result.Success();
    }

    public async Task<Result<IReadOnlyCollection<CameraSettingDto>>> GetCamerasAsync(CancellationToken cancellationToken = default)
    {
        var items = await _cameraSettingRepository.GetAllAsync(cancellationToken);
        return Result<IReadOnlyCollection<CameraSettingDto>>.Success(items.Select(x => x.ToDto()).ToList());
    }

    public async Task<Result> SaveCameraAsync(
        int? id,
        string cameraName,
        string streamUrl,
        bool isActive,
        bool captureOnSave,
        int cameraOrder,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireSuperAdmin(_userContext);
        if (!access.IsSuccess)
            return access;

        var allItems = await _cameraSettingRepository.GetAllAsync(cancellationToken);

        if (!id.HasValue && allItems.Count >= 4)
            return Result.Failure("Maximum 4 cameras are allowed.");

        var duplicateOrderExists = allItems.Any(x => x.CameraOrder == cameraOrder && x.Id != id);
        if (duplicateOrderExists)
            return Result.Failure("Another camera already uses this order.");

        CameraSetting? item = null;

        if (id.HasValue)
            item = await _cameraSettingRepository.GetByIdAsync(id.Value, cancellationToken);

        if (item is null)
        {
            item = new CameraSetting(cameraName, streamUrl, isActive, captureOnSave, cameraOrder);
            await _cameraSettingRepository.AddAsync(item, cancellationToken);
        }
        else
        {
            item.Update(cameraName, streamUrl, isActive, captureOnSave, cameraOrder);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<bool> IsFeatureEnabledAsync(
        FeatureToggleType feature,
        CancellationToken cancellationToken = default)
    {
        await EnsureRequiredFeatureTogglesAsync(cancellationToken);

        var toggle = await _serviceToggleRepository.GetByFeatureAsync(feature, cancellationToken);
        return toggle?.IsEnabled == true;
    }

    public async Task<IReadOnlyList<CameraSettingDto>> GetActiveCamerasOnlyAsync(
        CancellationToken cancellationToken = default)
    {
        var items = await _cameraSettingRepository.GetActiveAsync(cancellationToken);

        return items
            .OrderBy(x => x.CameraOrder)
            .Select(x => x.ToDto())
            .ToList();
    }

    public async Task<Result> ValidateCameraConfigurationAsync(CancellationToken cancellationToken = default)
    {
        var items = await _cameraSettingRepository.GetAllAsync(cancellationToken);

        if (items.Count > 4)
            return Result.Failure("Maximum 4 cameras are allowed.");

        var duplicateOrders = items
            .GroupBy(x => x.CameraOrder)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToArray();

        if (duplicateOrders.Length > 0)
            return Result.Failure("Camera order must be unique.");

        return Result.Success();
    }

    public Task<IReadOnlyList<string>> GetInstalledPrintersAsync()
    {
        return Task.Run(_printerDiscoveryService.GetInstalledPrinters);
    }

    public async Task<Result<PrinterSettingDto>> GetPrinterSettingAsync(CancellationToken cancellationToken = default)
    {
        var entity = await _printerSettingRepository.GetAsync(cancellationToken);
        var printerName = entity?.PrinterName;

        if (string.IsNullOrWhiteSpace(printerName))
            return Result<PrinterSettingDto>.Failure("Printer settings are missing. Select and save a printer before print-dependent flows run.");

        return Result<PrinterSettingDto>.Success(new PrinterSettingDto
        {
            PrinterName = printerName
        });
    }

    public async Task<Result> SavePrinterSettingAsync(
        string printerName,
        CancellationToken cancellationToken = default)
    {
        var access = AccessPolicy.RequireAdminOrAbove(_userContext);
        if (!access.IsSuccess)
            return access;

        try
        {
            if (string.IsNullOrWhiteSpace(printerName))
                return Result.Failure("Printer name is required.");

            var normalizedPrinterName = printerName.Trim();
            var installedPrinters = await Task.Run(_printerDiscoveryService.GetInstalledPrinters, cancellationToken);

            if (installedPrinters.Count == 0)
                return Result.Failure("No installed printers were found on this machine.");

            var printerExists = installedPrinters.Any(x =>
                x.Equals(normalizedPrinterName, StringComparison.OrdinalIgnoreCase));

            if (!printerExists)
                return Result.Failure("The selected printer is no longer installed.");

            await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var entity = await _printerSettingRepository.GetAsync(ct);

                if (entity is null)
                {
                    entity = new PrinterSetting(normalizedPrinterName);
                    await _printerSettingRepository.AddAsync(entity, ct);
                }
                else
                {
                    entity.Update(normalizedPrinterName);
                }
            }, cancellationToken);

            return Result.Success();
        }
        catch (Exception ex)
        {
            await _exceptionLogger.LogAsync(
                ex,
                "Printer setting save failed",
                nameof(SavePrinterSettingAsync),
                new ExceptionLogContext { MethodName = nameof(SavePrinterSettingAsync) }.Add("PrinterName", printerName),
                cancellationToken);
            return Result.Failure("Printer setting could not be saved. The error was logged for Super Admin review.");
        }
    }
}
