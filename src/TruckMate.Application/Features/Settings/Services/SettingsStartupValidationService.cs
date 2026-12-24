using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Settings.Services;

public sealed class SettingsStartupValidationService
{
    private static readonly IReadOnlyDictionary<FeatureToggleType, bool> RequiredFeatureToggleDefaults =
        Enum.GetValues<FeatureToggleType>().ToDictionary(feature => feature, _ => false);

    private readonly IServiceToggleRepository _serviceToggleRepository;
    private readonly ICompanyProfileRepository _companyProfileRepository;
    private readonly IIndicatorSettingRepository _indicatorSettingRepository;
    private readonly IPrinterSettingRepository _printerSettingRepository;
    private readonly IUnitOfWork _unitOfWork;

    public SettingsStartupValidationService(
        IServiceToggleRepository serviceToggleRepository,
        ICompanyProfileRepository companyProfileRepository,
        IIndicatorSettingRepository indicatorSettingRepository,
        IPrinterSettingRepository printerSettingRepository,
        IUnitOfWork unitOfWork)
    {
        _serviceToggleRepository = serviceToggleRepository;
        _companyProfileRepository = companyProfileRepository;
        _indicatorSettingRepository = indicatorSettingRepository;
        _printerSettingRepository = printerSettingRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result> ValidateAndRepairAsync(CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();

        await SeedMissingFeatureTogglesAsync(warnings, cancellationToken);
        await RepairCompanyProfileAsync(warnings, cancellationToken);
        await RepairIndicatorSettingsAsync(warnings, cancellationToken);
        await ValidatePrinterSettingsAsync(warnings, cancellationToken);

        if (warnings.Count == 0)
            return Result.Success();

        var warningMessage = string.Join(" ", warnings);
        global::System.Diagnostics.Trace.TraceWarning(
            "TruckMate startup settings repaired successfully: {0}",
            warningMessage);

        return Result.Success(warnings.ToArray());
    }

    private async Task SeedMissingFeatureTogglesAsync(List<string> warnings, CancellationToken cancellationToken)
    {
        var toggles = await _serviceToggleRepository.GetAllAsync(cancellationToken);
        var existing = toggles.Select(x => x.Feature).ToHashSet();
        var missing = RequiredFeatureToggleDefaults
            .Where(x => !existing.Contains(x.Key))
            .ToArray();

        if (missing.Length == 0)
            return;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var (feature, defaultValue) in missing)
            {
                await _serviceToggleRepository.AddAsync(new ServiceToggle(feature, defaultValue), ct);
            }
        }, cancellationToken);

        warnings.Add("Missing feature toggles were seeded with explicit disabled defaults: " +
            string.Join(", ", missing.Select(x => x.Key)) + ".");
    }

    private async Task RepairCompanyProfileAsync(List<string> warnings, CancellationToken cancellationToken)
    {
        var companyProfile = await _companyProfileRepository.GetAsync(cancellationToken);
        if (companyProfile is not null)
            return;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await _companyProfileRepository.GetAsync(ct);
            if (existing is null)
            {
                await _companyProfileRepository.AddAsync(
                    new CompanyProfile(
                        name: "Company",
                        address: string.Empty,
                        contact: null,
                        logoPath: null,
                        headerText: null,
                        footerText: null),
                    ct);
            }
        }, cancellationToken);

        warnings.Add("Company profile was missing and was repaired with a default unconfigured profile.");
    }

    private async Task RepairIndicatorSettingsAsync(List<string> warnings, CancellationToken cancellationToken)
    {
        var indicatorSettings = await _indicatorSettingRepository.GetCurrentAsync(cancellationToken);
        if (indicatorSettings is not null)
            return;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await _indicatorSettingRepository.GetCurrentAsync(ct);
            if (existing is null)
            {
                await _indicatorSettingRepository.AddAsync(
                    new IndicatorSetting(
                        isEnabled: false,
                        indicatorType: IndicatorType.Unknown,
                        communicationMode: IndicatorCommunicationMode.Serial,
                        protocolProfile: IndicatorProtocolProfile.Default,
                        serialPortName: null,
                        baudRate: null,
                        parity: null,
                        dataBits: null,
                        stopBits: null,
                        ipAddress: null,
                        port: null,
                        stableHoldMilliseconds: 2000,
                        readTimeoutMilliseconds: 500,
                        maxReadingAgeMilliseconds: 3000,
                        reconnectDelayMilliseconds: 3000,
                        minAllowedWeight: 0,
                        maxAllowedWeight: 60000,
                        enableRawLogging: false),
                    ct);
            }
        }, cancellationToken);

        warnings.Add("Indicator settings were missing and were repaired with disabled defaults.");
    }

    private async Task ValidatePrinterSettingsAsync(List<string> warnings, CancellationToken cancellationToken)
    {
        var printerSettings = await _printerSettingRepository.GetAsync(cancellationToken);
        if (printerSettings is not null)
            return;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await _printerSettingRepository.GetAsync(ct);
            if (existing is null)
                await _printerSettingRepository.AddAsync(new PrinterSetting(string.Empty), ct);
        }, cancellationToken);

        warnings.Add("Printer settings were missing and were repaired with an unconfigured default printer setting.");
    }
}
