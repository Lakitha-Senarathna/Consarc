using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Files;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Mobile;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Mappings;
using TruckMate.Application.Printing;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Features.Transactions.Services;

public sealed class TransactionApplicationService
{
    private readonly IWeighTransactionRepository _transactionRepository;
    private readonly IWeighTransactionBagDetailRepository _bagDetailRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IMaterialRepository _materialRepository;
    private readonly IBagRepository _bagRepository;
    private readonly ITransporterRepository _transporterRepository;
    private readonly IDriverRepository _driverRepository;
    private readonly IUserRepository _userRepository;
    private readonly IVehicleRepository _vehicleRepository;
    private readonly ICompanyProfileRepository _companyProfileRepository;
    private readonly IPrinterSettingRepository _printerSettingRepository;
    private readonly IIndicatorSettingRepository _indicatorSettingRepository;
    private readonly IServiceToggleRepository _serviceToggleRepository;
    private readonly ICameraSettingRepository _cameraSettingRepository;
    private readonly IAuditTrailRepository _auditTrailRepository;
    private readonly IHardwareLogRepository _hardwareLogRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IIndicatorReader _indicatorReader;
    private readonly ICameraService _cameraService;
    private readonly IBarrierController _barrierController;
    private readonly ITrafficLightController _trafficLightController;
    private readonly IPdfGenerator _pdfGenerator;
    private readonly IPrintService _printService;
    private readonly IFileStorage _fileStorage;
    private readonly IFilePathProvider _filePathProvider;
    private readonly IUserContext _userContext;
    private readonly IWeightStabilityPolicy _weightStabilityPolicy;
    private readonly IExceptionLogger _exceptionLogger;
    private readonly ITransactionNumberAllocator _transactionNumberAllocator;
    private readonly IDatabaseFailureClassifier _databaseFailureClassifier;
    private readonly ITransactionOutputJobService _outputJobService;
    private readonly IMobileSyncQueueService _mobileSyncQueueService;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IErpOutboxService? _erpOutboxService;
    private readonly IMasterDataLookupCache? _masterDataCache;
    private readonly IGatePassSyncService? _gatePassSyncService;
    private readonly IAnprTransactionSnapshotService? _anprSnapshotService;

    public TransactionApplicationService(
        IWeighTransactionRepository transactionRepository,
        IWeighTransactionBagDetailRepository bagDetailRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        IBagRepository bagRepository,
        ITransporterRepository transporterRepository,
        IDriverRepository driverRepository,
        IUserRepository userRepository,
        IVehicleRepository vehicleRepository,
        ICompanyProfileRepository companyProfileRepository,
        IPrinterSettingRepository printerSettingRepository,
        IIndicatorSettingRepository indicatorSettingRepository,
        IServiceToggleRepository serviceToggleRepository,
        ICameraSettingRepository cameraSettingRepository,
        IAuditTrailRepository auditTrailRepository,
        IHardwareLogRepository hardwareLogRepository,
        IUnitOfWork unitOfWork,
        IIndicatorReader indicatorReader,
        ICameraService cameraService,
        IBarrierController barrierController,
        ITrafficLightController trafficLightController,
        IPdfGenerator pdfGenerator,
        IPrintService printService,
        IFileStorage fileStorage,
        IFilePathProvider filePathProvider,
        IUserContext userContext,
        IWeightStabilityPolicy weightStabilityPolicy,
        ITransactionNumberAllocator transactionNumberAllocator,
        IDatabaseFailureClassifier databaseFailureClassifier,
        IMobileSyncQueueService mobileSyncQueueService,
        IExceptionLogger exceptionLogger,
        ITransactionOutputJobService outputJobService,
        IDateTimeProvider? dateTimeProvider = null,
        IErpOutboxService? erpOutboxService = null,
        IMasterDataLookupCache? masterDataCache = null,
        IGatePassSyncService? gatePassSyncService = null,
        IAnprTransactionSnapshotService? anprSnapshotService = null)
    {
        _gatePassSyncService = gatePassSyncService;
        _anprSnapshotService = anprSnapshotService;
        _transactionRepository = transactionRepository;
        _bagDetailRepository = bagDetailRepository;
        _supplierRepository = supplierRepository;
        _materialRepository = materialRepository;
        _bagRepository = bagRepository;
        _transporterRepository = transporterRepository;
        _driverRepository = driverRepository;
        _userRepository = userRepository;
        _vehicleRepository = vehicleRepository;
        _companyProfileRepository = companyProfileRepository;
        _printerSettingRepository = printerSettingRepository;
        _indicatorSettingRepository = indicatorSettingRepository;
        _serviceToggleRepository = serviceToggleRepository;
        _cameraSettingRepository = cameraSettingRepository;
        _auditTrailRepository = auditTrailRepository;
        _hardwareLogRepository = hardwareLogRepository;
        _unitOfWork = unitOfWork;
        _indicatorReader = indicatorReader;
        _cameraService = cameraService;
        _barrierController = barrierController;
        _trafficLightController = trafficLightController;
        _pdfGenerator = pdfGenerator;
        _printService = printService;
        _fileStorage = fileStorage;
        _filePathProvider = filePathProvider;
        _userContext = userContext;
        _weightStabilityPolicy = weightStabilityPolicy;
        _exceptionLogger = exceptionLogger;
        _transactionNumberAllocator = transactionNumberAllocator;
        _databaseFailureClassifier = databaseFailureClassifier;
        _outputJobService = outputJobService;
        _mobileSyncQueueService = mobileSyncQueueService;
        _dateTimeProvider = dateTimeProvider ?? ApplicationDateTimeProvider.Instance;
        _erpOutboxService = erpOutboxService;
        _masterDataCache = masterDataCache;
    }

    private sealed class ApplicationDateTimeProvider : IDateTimeProvider
    {
        public static readonly ApplicationDateTimeProvider Instance = new();

        private ApplicationDateTimeProvider()
        {
        }

        public DateTime Now => DateTime.Now;

        public DateTime UtcNow => DateTime.Now;
    }

    private sealed record FirstWeightCoreSaveResult(
        WeighTransaction Transaction,
        Supplier Supplier,
        Material Material,
        bool SupplierCreated,
        bool MaterialCreated);

    private sealed record ResolvedSupplier(Supplier Entity, bool WasCreated);

    private sealed record ResolvedMaterial(Material Entity, bool WasCreated);

    private sealed record SecondWeightCoreSaveResult(
        long TransactionId,
        string TransactionNumber);

    public async Task<Result<IReadOnlyList<ActiveBagOptionDto>>> GetActiveBagOptionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_userContext.GetCurrentUser().IsAuthenticated)
            return Result<IReadOnlyList<ActiveBagOptionDto>>.Failure("User is not authenticated.");

        var bags = await _bagRepository.SearchAsync(null, false, cancellationToken);
        return Result<IReadOnlyList<ActiveBagOptionDto>>.Success(
            bags.Select(x => new ActiveBagOptionDto(x.Id, x.Code, x.Name, x.UnitWeightGrams)).ToArray());
    }

    public async Task<Result<WeighTransactionDto>> CreateFirstWeightAsync(
        CreateFirstWeightCommand command,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var currentUser = _userContext.GetCurrentUser();
            if (!currentUser.IsAuthenticated)
            {
                await AuditBusinessFailureAsync(
                    null,
                    "UNAUTHENTICATED_TRANSACTION_ATTEMPT",
                    "Unauthenticated user attempted to create first weight.",
                    null,
                    command.VehicleNumber,
                    cancellationToken);
                return Result<WeighTransactionDto>.Failure("User is not authenticated.");
            }

            // Application-layer enforcement: the Auditor role is read-only and may never record a weighing.
            if (!AccessPolicy.IsOperationalUser(currentUser))
            {
                await AuditBusinessFailureAsync(
                    currentUser.UserId > 0 ? currentUser.UserId : (int?)null,
                    "UNAUTHORIZED_TRANSACTION_ATTEMPT",
                    $"Role {currentUser.RoleId} attempted to create first weight.",
                    null,
                    command.VehicleNumber,
                    cancellationToken);
                return Result<WeighTransactionDto>.Failure(AccessPolicy.OperationalUserMessage);
            }

            if (string.IsNullOrWhiteSpace(command.VehicleNumber))
                return Result<WeighTransactionDto>.Failure("Vehicle number is required.");

            // ERP Gate Pass: when the integration is enabled a verified, currently associated Gate Pass is mandatory. This is
            // enforced here (not only on the screen) and the Gate Pass, flow, direction and ERP record always come from the
            // server-side verification, never from the command.
            GatePassVerification? gatePass = null;
            if (_gatePassSyncService is not null)
            {
                var mode = await _gatePassSyncService.GetModeAsync(cancellationToken);
                if (mode.IsEnabled)
                {
                    if (!mode.IsConfigured)
                    {
                        return Result<WeighTransactionDto>.Failure(
                            (mode.ConfigurationProblem ?? "The ERP connection is not configured.") +
                            " First Weight cannot be saved until a Super Admin fixes it.");
                    }

                    var verified = _gatePassSyncService.ValidateVerification(
                        command.GatePassVerificationId, command.VehicleNumber, currentUser.UserId);
                    if (!verified.IsSuccess || verified.Value is null)
                    {
                        await AuditBusinessFailureAsync(
                            currentUser.UserId,
                            "GATE_PASS_NOT_VERIFIED",
                            $"First weight refused for vehicle {command.VehicleNumber}: {verified.Error}",
                            null,
                            command.VehicleNumber,
                            cancellationToken);
                        return Result<WeighTransactionDto>.Failure(verified.Error!);
                    }

                    gatePass = verified.Value;
                    command = ApplyGatePassToCommand(command, gatePass);
                }
            }

            if (command.DirectionType is not DirectionType.GR and not DirectionType.GD and not DirectionType.IT)
                return Result<WeighTransactionDto>.Failure("A valid direction is required.");

            var purchaseOrderNumber = NormalizePurchaseOrderNumber(command.PurchaseOrderNumber);
            if (purchaseOrderNumber is not null && purchaseOrderNumber.Length > 100)
                return Result<WeighTransactionDto>.Failure("PO Number cannot exceed 100 characters.");

            if (command.BagCount.HasValue && command.BagCount.Value < 0)
                return Result<WeighTransactionDto>.Failure("Bag Count cannot be negative.");

            if (command.BagLines.Any(x => x.BagId <= 0 || x.Count <= 0) ||
                command.BagLines.Select(x => x.BagId).Distinct().Count() != command.BagLines.Count)
                return Result<WeighTransactionDto>.Failure("Bag lines require a valid Bag Type and positive count, without duplicates.");

            if (await _transactionRepository.HasPendingTransactionAsync(command.VehicleNumber, cancellationToken))
            {
                await AuditBusinessFailureAsync(
                    currentUser.UserId,
                    "DUPLICATE_PENDING_VEHICLE",
                    $"Rejected duplicate pending transaction for vehicle {command.VehicleNumber}.",
                    null,
                    command.VehicleNumber,
                    cancellationToken);
                return Result<WeighTransactionDto>.Failure("A pending transaction already exists for this vehicle.");
            }

            var supplierName = NormalizeLookupName(command.SupplierName);
            var materialName = NormalizeLookupName(command.MaterialName);

            if (command.SupplierId <= 0 && supplierName is null)
                return Result<WeighTransactionDto>.Failure("Supplier is required.");

            if (command.MaterialId <= 0 && materialName is null)
                return Result<WeighTransactionDto>.Failure("Material is required.");

            if (command.TransporterId.HasValue)
            {
                var transporter = await _transporterRepository.GetByIdAsync(command.TransporterId.Value, cancellationToken);
                if (transporter is null || !transporter.IsActive)
                    return Result<WeighTransactionDto>.Failure("Transporter not found or inactive.");
            }

            if (command.DriverId.HasValue)
            {
                var driver = await _driverRepository.GetByIdAsync(command.DriverId.Value, cancellationToken);
                if (driver is null || !driver.IsActive)
                    return Result<WeighTransactionDto>.Failure("Driver not found or inactive.");
            }

            var weightResult = await ResolveValidatedWeightAsync(command.ManualWeight, command.IsManualEntry, cancellationToken);
            if (!weightResult.IsSuccess)
                return Result<WeighTransactionDto>.Failure(weightResult.Error!);

            var capturedWeight = weightResult.Value;

            var vehicle = await _vehicleRepository.GetByRegistrationNumberAsync(command.VehicleNumber, cancellationToken);
            if (vehicle is not null && !vehicle.IsWeightWithinRange(capturedWeight))
                return Result<WeighTransactionDto>.Failure("Weight is outside configured vehicle range.");

            var normalizedJobNo = NormalizeJobNo(command.JobNo);
            string? validatedJobNo = null;

            if (normalizedJobNo is not null)
            {
                var normalized = normalizedJobNo.ToUpperInvariant();

                if (!normalized.StartsWith(DimoJobNumberHelper.Prefix, StringComparison.OrdinalIgnoreCase))
                    return Result<WeighTransactionDto>.Failure("Invalid Job No prefix.");

                var shortPart = normalized[DimoJobNumberHelper.Prefix.Length..];
                var parts = shortPart.Split('/');

                if (parts.Length != 2 ||
                    !DimoJobNumberHelper.IsValidFinancialYear(parts[0]) ||
                    !DimoJobNumberHelper.IsValidRunningNumber(parts[1]))
                {
                    return Result<WeighTransactionDto>.Failure("Invalid Job No format. Example: 10104901/SF/27/Z1234.");
                }

                validatedJobNo = normalized;
            }

            var coreSave = await SaveFirstWeightCoreAsync(
                command,
                currentUser,
                capturedWeight,
                validatedJobNo,
                supplierName,
                materialName,
                allowMasterDataRetry: true,
                cancellationToken,
                gatePass);

            if (!coreSave.IsSuccess || coreSave.Value is null)
                return Result<WeighTransactionDto>.Failure(coreSave.Error!);

            // Committed: this verification is now spent and can never open another First Weight.
            if (gatePass is not null)
                _gatePassSyncService!.ConsumeVerification(gatePass.Id);

            var entity = coreSave.Value.Transaction;
            var supplier = coreSave.Value.Supplier;
            var material = coreSave.Value.Material;

            var warnings = new List<string>();
            try
            {
                entity = await RunFirstWeightPostCommitStepsAsync(command, currentUser, coreSave.Value, warnings, cancellationToken);
            }
            catch (Exception postCommitException)
            {
                // The weighing is already committed. Nothing after this point may report it as failed or invite the
                // operator to save it again; the failure is logged and surfaced as a safe warning instead.
                await LogExceptionAsync(
                    postCommitException,
                    "Post-commit step failed after first weight was saved",
                    nameof(CreateFirstWeightAsync),
                    CancellationToken.None,
                    new ExceptionLogContext
                    {
                        MethodName = nameof(CreateFirstWeightAsync),
                        TransactionNumber = entity.TransactionNumber,
                        VehicleNumber = entity.VehicleNumber
                    });
                warnings.Add(PostCommitWarning("First weight"));
            }

            return Result<WeighTransactionDto>.Success(entity.ToDto(), warnings);
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "Create first weight failed",
                nameof(CreateFirstWeightAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(CreateFirstWeightAsync),
                    TransactionNumber = command.TransactionNumber,
                    VehicleNumber = command.VehicleNumber
                }.Add("SupplierName", command.SupplierName)
                 .Add("SupplierId", command.SupplierId)
                 .Add("MaterialName", command.MaterialName)
                 .Add("MaterialId", command.MaterialId)
                 .Add("FirstWeight", command.ManualWeight)
                 .Add("Direction", command.DirectionType)
                 .Add("JobNo", command.JobNo));
            return Result<WeighTransactionDto>.Failure(
                "Could not save first weight. The software will remain open.");
        }
    }

    /// <summary>
    /// Side effects that run AFTER the first weight is committed (master-data cache refresh, mobile queue, snapshots,
    /// PDF and print queueing). They may fail without affecting the saved weighing; the caller turns a failure into a warning.
    /// </summary>
    private async Task<WeighTransaction> RunFirstWeightPostCommitStepsAsync(
        CreateFirstWeightCommand command,
        CurrentUser currentUser,
        FirstWeightCoreSaveResult core,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var entity = core.Transaction;
        var supplier = core.Supplier;
        var material = core.Material;

        await RefreshMasterDataCacheAfterFirstWeightAsync(
            core.SupplierCreated,
            core.MaterialCreated,
            warnings);

        await TryQueueMobileSyncAsync(
            new MobileTransactionSyncDto
            {
                TransactionNo = entity.TransactionNumber,
                VehicleNo = entity.VehicleNumber,
                SupplierName = supplier.Name,
                MaterialName = material.Name,
                FirstWeight = entity.FirstWeight,
                SecondWeight = null,
                NetWeight = null,
                FirstWeightRemark = entity.Remarks
                    .OrderBy(x => x.CreatedAtUtc)
                    .FirstOrDefault(x => x.IsInitial)?.Text,
                SecondWeightRemark = null,
                OperatorName = currentUser.Username,
                Status = "Pending", //change FirstWeight in to Pending by Nimesh
                FirstWeightAt = entity.FirstWeightDateTimeUtc,
                SecondWeightAt = null
            },
            entity,
            nameof(CreateFirstWeightAsync),
            cancellationToken);

        var snapshotPaths = Array.Empty<string>();
        if (await IsFeatureEnabledAsync(FeatureToggleType.Cctv, cancellationToken) && command.CaptureSnapshots)
        {
            var warning = await TryCaptureAndSaveSnapshotsAsync(entity, WeighStage.FirstWeight, 1, cancellationToken);
            if (warning is not null)
            {
                warnings.Add(warning);
                entity = await _transactionRepository.GetByTransactionNumberAsync(entity.TransactionNumber, cancellationToken) ?? entity;
            }

            snapshotPaths = entity.Snapshots
                .Where(x => x.WeighStage == WeighStage.FirstWeight)
                .SelectMany(x => new[] { x.Cam1ImagePath, x.Cam2ImagePath, x.Cam3ImagePath, x.Cam4ImagePath })
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Cast<string>()
                .ToArray();
        }

        await TryCaptureAndSaveAnprSnapshotAsync(entity, WeighStage.FirstWeight, 1, cancellationToken);

        var companyProfile = await _companyProfileRepository.GetAsync(cancellationToken);
        if (companyProfile is not null)
        {
            if (await IsFeatureEnabledAsync(FeatureToggleType.PdfAutoSave, cancellationToken))
            {
                var warning = await TryEnqueuePdfGenerationAsync(
                    entity,
                    PdfVersionType.FirstWeightSlip,
                    currentUser.UserId,
                    "First weight was saved, but PDF generation could not be queued.",
                    cancellationToken);
                if (warning is not null)
                {
                    warnings.Add(warning);
                    entity = await _transactionRepository.GetByTransactionNumberAsync(entity.TransactionNumber, cancellationToken) ?? entity;
                }
            }

            //if (command.AutoPrintFirstWeight &&
            //    command.PrintMode == TicketPrintMode.Split &&
            //    await IsFeatureEnabledAsync(FeatureToggleType.PrintService, cancellationToken) &&
            //    await IsFeatureEnabledAsync(FeatureToggleType.AutoPrintFirstWeight, cancellationToken))
            //{
            //    var warning = await TryEnqueueTicketPrintAsync(
            //        entity,
            //        TicketPrintLayout.SplitFirstPass,
            //        TicketPrintJobSource.AutoFirstWeight,
            //        currentUser.UserId,
            //        "First weight was saved, but ticket print could not be queued.",
            //        cancellationToken);

            //    if (warning is not null)
            //    {
            //        warnings.Add(warning);
            //        entity = await _transactionRepository.GetByTransactionNumberAsync(entity.TransactionNumber, cancellationToken) ?? entity;
            //    }
            //}

            var printServiceEnabled = await IsFeatureEnabledAsync(FeatureToggleType.PrintService, cancellationToken);
            var autoPrintFirstWeightEnabled = await IsFeatureEnabledAsync(FeatureToggleType.AutoPrintFirstWeight, cancellationToken);
            var shouldPrintFirstWeight =
                command.AutoPrintFirstWeight &&
                command.PrintMode == TicketPrintMode.Split &&
                printServiceEnabled &&
                autoPrintFirstWeightEnabled;

            TraceTicketPrintDecision(
                nameof(CreateFirstWeightAsync),
                entity,
                TicketPrintLayout.SplitFirstPass,
                TicketPrintJobSource.AutoFirstWeight,
                shouldPrintFirstWeight,
                ("CommandAutoPrintFirstWeight", command.AutoPrintFirstWeight),
                ("PrintMode", command.PrintMode),
                ("PrintServiceEnabled", printServiceEnabled),
                ("AutoPrintFirstWeightEnabled", autoPrintFirstWeightEnabled),
                ("CompanyProfileConfigured", true));

            if (shouldPrintFirstWeight)
            {
                var warning = await TryEnqueueTicketPrintAsync(
                    entity,
                    TicketPrintLayout.SplitFirstPass,
                    TicketPrintJobSource.AutoFirstWeight,
                    currentUser.UserId,
                    "First weight was saved, but ticket print could not be queued.",
                    cancellationToken);

                if (warning is not null)
                {
                    warnings.Add(warning);
                    entity = await _transactionRepository.GetByTransactionNumberAsync(entity.TransactionNumber, cancellationToken) ?? entity;
                }
            }
        }
        else
        {
            TraceTicketPrintDecision(
                nameof(CreateFirstWeightAsync),
                entity,
                TicketPrintLayout.SplitFirstPass,
                TicketPrintJobSource.AutoFirstWeight,
                false,
                ("CommandAutoPrintFirstWeight", command.AutoPrintFirstWeight),
                ("PrintMode", command.PrintMode),
                ("CompanyProfileConfigured", false));
        }

        return entity;
    }

    private static string PostCommitWarning(string what) =>
        $"{what} was saved, but some follow-up steps (printing, PDF or sync) did not complete. Do not save it again; ask an Admin to reprint if needed.";

    /// <summary>
    /// Side effects that run AFTER the second weight (and its atomic ERP outbox row) is committed: mobile queue,
    /// snapshots, PDF and print queueing. A failure here never changes the fact that the weighing is saved.
    /// </summary>
    private async Task<WeighTransaction> RunSecondWeightPostCommitStepsAsync(
        WeighTransaction entity,
        CompleteSecondWeightCommand command,
        CurrentUser currentUser,
        string transactionNumber,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        entity = await _transactionRepository.GetByTransactionNumberAsync(
            transactionNumber,
            cancellationToken) ?? entity;

        var supplier = await _supplierRepository.GetByIdAsync(entity.SupplierId, cancellationToken);
        var material = await _materialRepository.GetByIdAsync(entity.MaterialId, cancellationToken);

        await TryQueueMobileSyncAsync(
            new MobileTransactionSyncDto
            {
                TransactionNo = entity.TransactionNumber,
                VehicleNo = entity.VehicleNumber,
                SupplierName = entity.SupplierNameSnapshot ?? supplier?.Name ?? string.Empty,
                MaterialName = entity.MaterialNameSnapshot ?? material?.Name ?? string.Empty,
                FirstWeight = entity.FirstWeight,
                SecondWeight = entity.SecondWeight,
                NetWeight = entity.NetWeight,
                FirstWeightRemark = entity.Remarks
                    .OrderBy(x => x.CreatedAtUtc)
                    .FirstOrDefault(x => x.IsInitial)?.Text,
                SecondWeightRemark = entity.Remarks
                    .OrderByDescending(x => x.CreatedAtUtc)
                    .FirstOrDefault(x => !x.IsInitial)?.Text,
                OperatorName = currentUser.Username,
                Status = "Completed",
                FirstWeightAt = entity.FirstWeightDateTimeUtc,
                SecondWeightAt = entity.SecondWeightDateTimeUtc
            },
            entity,
            nameof(CompleteSecondWeightAsync),
            cancellationToken);


        if (await IsFeatureEnabledAsync(FeatureToggleType.Cctv, cancellationToken) && command.CaptureSnapshots)
        {
            var warning = await TryCaptureAndSaveSnapshotsAsync(entity, WeighStage.SecondWeight, 2, cancellationToken);
            if (warning is not null)
            {
                warnings.Add(warning);
                entity = await _transactionRepository.GetByTransactionNumberAsync(entity.TransactionNumber, cancellationToken) ?? entity;
            }
        }

        await TryCaptureAndSaveAnprSnapshotAsync(entity, WeighStage.SecondWeight, 2, cancellationToken);

        var companyProfile = await _companyProfileRepository.GetAsync(cancellationToken);
        if (companyProfile is not null)
        {
            var dto = entity.ToDto();
            var allSnapshots = dto.Snapshots
                .SelectMany(x => new[] { x.Cam1ImagePath, x.Cam2ImagePath, x.Cam3ImagePath, x.Cam4ImagePath })
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Cast<string>()
                .ToArray();

            if (await IsFeatureEnabledAsync(FeatureToggleType.PdfAutoSave, cancellationToken))
            {
                var warning = await TryEnqueuePdfGenerationAsync(
                    entity,
                    PdfVersionType.FinalTicket,
                    currentUser.UserId,
                    "Transaction was saved, but final PDF generation could not be queued.",
                    cancellationToken);
                if (warning is not null)
                {
                    warnings.Add(warning);
                    entity = await _transactionRepository.GetByTransactionNumberAsync(entity.TransactionNumber, cancellationToken) ?? entity;
                }
            }

            var printServiceEnabled = await IsFeatureEnabledAsync(FeatureToggleType.PrintService, cancellationToken);
            var shouldPrintFinalTicket =
                command.PrintFinalTicket &&
                entity.PrintMode != TicketPrintMode.None &&
                printServiceEnabled;

            if (shouldPrintFinalTicket)
            {
                var layout = entity.PrintMode == TicketPrintMode.Full
                    ? TicketPrintLayout.FullFinal
                    : TicketPrintLayout.SplitSecondPass;

                TraceTicketPrintDecision(
                    nameof(CompleteSecondWeightAsync),
                    entity,
                    layout,
                    TicketPrintJobSource.AutoFinalTicket,
                    true,
                    ("CommandPrintFinalTicket", command.PrintFinalTicket),
                    ("PrintMode", entity.PrintMode),
                    ("PrintServiceEnabled", printServiceEnabled));

                var warning = await TryEnqueueTicketPrintAsync(
                    entity,
                    layout,
                    TicketPrintJobSource.AutoFinalTicket,
                    currentUser.UserId,
                    "Transaction was saved, but final ticket print could not be queued.",
                    cancellationToken);

                if (warning is not null)
                    warnings.Add(warning);
            }
            else
            {
                var layout = entity.PrintMode == TicketPrintMode.Full
                    ? TicketPrintLayout.FullFinal
                    : TicketPrintLayout.SplitSecondPass;

                TraceTicketPrintDecision(
                    nameof(CompleteSecondWeightAsync),
                    entity,
                    layout,
                    TicketPrintJobSource.AutoFinalTicket,
                    false,
                    ("CommandPrintFinalTicket", command.PrintFinalTicket),
                    ("PrintMode", entity.PrintMode),
                    ("PrintServiceEnabled", printServiceEnabled));
            }
        }

        return entity;
    }

    public async Task<Result<WeighTransactionDto>> CompleteSecondWeightAsync(
        CompleteSecondWeightCommand command,
        CancellationToken cancellationToken = default)
    {
        try
        {
            _unitOfWork.ClearChanges();

            var currentUser = _userContext.GetCurrentUser();
            if (!currentUser.IsAuthenticated)
            {
                await AuditBusinessFailureAsync(
                    null,
                    "UNAUTHENTICATED_TRANSACTION_ATTEMPT",
                    "Unauthenticated user attempted to complete second weight.",
                    null,
                    command.VehicleNumber,
                    cancellationToken);
                return Result<WeighTransactionDto>.Failure("User is not authenticated.");
            }

            if (!AccessPolicy.IsOperationalUser(currentUser))
            {
                await AuditBusinessFailureAsync(
                    currentUser.UserId > 0 ? currentUser.UserId : (int?)null,
                    "UNAUTHORIZED_TRANSACTION_ATTEMPT",
                    $"Role {currentUser.RoleId} attempted to complete second weight.",
                    null,
                    command.VehicleNumber,
                    cancellationToken);
                return Result<WeighTransactionDto>.Failure(AccessPolicy.OperationalUserMessage);
            }

            var entity = !string.IsNullOrWhiteSpace(command.TransactionNumber)
                ? await _transactionRepository.GetByTransactionNumberAsync(command.TransactionNumber, cancellationToken)
                : await _transactionRepository.GetPendingByVehicleNumberAsync(command.VehicleNumber, cancellationToken);

            if (entity is null)
                return Result<WeighTransactionDto>.Failure("Pending transaction not found for this vehicle.");

            if (!string.Equals(entity.VehicleNumber, command.VehicleNumber.Trim().ToUpperInvariant(), StringComparison.OrdinalIgnoreCase))
                return Result<WeighTransactionDto>.Failure("The selected transaction no longer matches this vehicle. Please refresh.");

            if (entity.Status == TransactionStatus.Completed)
                return Result<WeighTransactionDto>.Failure("This transaction is already completed. Please refresh.");

            if (entity.Status != TransactionStatus.Pending)
                return Result<WeighTransactionDto>.Failure("This transaction can no longer be completed. Please refresh.");

            var weightResult = await ResolveValidatedWeightAsync(command.ManualWeight, command.IsManualEntry, cancellationToken);
            if (!weightResult.IsSuccess)
                return Result<WeighTransactionDto>.Failure(weightResult.Error!);

            var capturedWeight = weightResult.Value;

            var vehicle = await _vehicleRepository.GetByRegistrationNumberAsync(command.VehicleNumber, cancellationToken);
            if (vehicle is not null && !vehicle.IsWeightWithinRange(capturedWeight))
                return Result<WeighTransactionDto>.Failure("Weight is outside configured vehicle range.");

            var coreSave = await CompleteSecondWeightCoreAsync(
                command,
                currentUser,
                capturedWeight,
                cancellationToken);

            if (!coreSave.IsSuccess || coreSave.Value is null)
                return Result<WeighTransactionDto>.Failure(coreSave.Error!);

            var warnings = new List<string>();
            try
            {
                entity = await RunSecondWeightPostCommitStepsAsync(
                    entity, command, currentUser, coreSave.Value.TransactionNumber, warnings, cancellationToken);
            }
            catch (Exception postCommitException)
            {
                // The weighing (with its ERP outbox row) is already committed; see the first weight for the rationale.
                await LogExceptionAsync(
                    postCommitException,
                    "Post-commit step failed after second weight was saved",
                    nameof(CompleteSecondWeightAsync),
                    CancellationToken.None,
                    new ExceptionLogContext
                    {
                        MethodName = nameof(CompleteSecondWeightAsync),
                        TransactionNumber = entity.TransactionNumber,
                        VehicleNumber = entity.VehicleNumber
                    });
                warnings.Add(PostCommitWarning("Second weight"));
            }

            return Result<WeighTransactionDto>.Success(entity.ToDto(), warnings);
        }
        catch (Exception ex)
        {
            var concurrencyFailure = IsDbUpdateConcurrencyException(ex);
            if (concurrencyFailure)
                _unitOfWork.ClearChanges();

            await LogExceptionAsync(
                ex,
                "Complete second weight failed",
                nameof(CompleteSecondWeightAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(CompleteSecondWeightAsync),
                    TransactionNumber = command.TransactionNumber,
                    VehicleNumber = command.VehicleNumber
                }.Add("SecondWeight", command.ManualWeight)
                 .Add("PrintFinalTicket", command.PrintFinalTicket)
                 .Add("CaptureSnapshots", command.CaptureSnapshots));

            return concurrencyFailure
                ? Result<WeighTransactionDto>.Failure("This transaction was updated by another operation. Please refresh and try again.")
                : Result<WeighTransactionDto>.Failure("Could not save the weight. Please check the database connection and try again. The application will remain open.");
        }
    }

    private async Task<Result<SecondWeightCoreSaveResult>> CompleteSecondWeightCoreAsync(
        CompleteSecondWeightCommand command,
        CurrentUser currentUser,
        decimal capturedWeight,
        CancellationToken cancellationToken)
    {
        try
        {
            WeighTransaction? completed = null;

            await _unitOfWork.ExecuteInTransactionAsync(async txToken =>
            {
                var entity = command.TransactionId > 0
                    ? await _transactionRepository.GetByIdAsync(command.TransactionId, txToken)
                    : !string.IsNullOrWhiteSpace(command.TransactionNumber)
                        ? await _transactionRepository.GetByTransactionNumberAsync(command.TransactionNumber, txToken)
                        : await _transactionRepository.GetPendingByVehicleNumberAsync(command.VehicleNumber, txToken);

                if (entity is null)
                    throw new SecondWeightValidationException("Pending transaction not found for this vehicle.");

                if (!string.IsNullOrWhiteSpace(command.TransactionNumber) &&
                    !string.Equals(entity.TransactionNumber, command.TransactionNumber.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new SecondWeightValidationException("The selected transaction no longer matches the pending record. Please refresh.");
                }

                if (!string.Equals(entity.VehicleNumber, command.VehicleNumber.Trim().ToUpperInvariant(), StringComparison.OrdinalIgnoreCase))
                    throw new SecondWeightValidationException("The selected transaction no longer matches this vehicle. Please refresh.");

                if (entity.Status != TransactionStatus.Pending)
                    throw new SecondWeightValidationException("This transaction is no longer pending.");

                if (entity.SupplierId <= 0)
                    throw new SecondWeightValidationException("Supplier is required.");

                if (entity.MaterialId <= 0)
                    throw new SecondWeightValidationException("Material is required.");

                if (await _bagDetailRepository.ExistsForTransactionAsync(entity.Id, txToken))
                    throw new SecondWeightValidationException("This transaction has already been completed and cannot be changed.");

                var finalPurchaseOrderNumber = ResolvePurchaseOrderNumber(entity.PurchaseOrderNumber, command.PurchaseOrderNumber);

                // A PO number is an Eco Spices-era requirement; a transaction identified by an ERP Gate Pass does not need one.
                if (finalPurchaseOrderNumber is null && !entity.HasGatePass)
                    throw new SecondWeightValidationException("PO Number is required to complete this transaction.");

                // ERP rule (Weighbridge API): tare (unloaded, second weight) must be LESS than gross (loaded, first weight). The
                // values are never swapped for the operator: the weighing is refused so it can be checked and repeated.
                if (entity.HasGatePass && capturedWeight >= entity.FirstWeight)
                    throw new SecondWeightValidationException(
                        $"The second (tare) weight {capturedWeight:0.##} kg is not lighter than the first (gross) weight {entity.FirstWeight:0.##} kg. " +
                        "The ERP requires tare to be less than gross, so this weighing was not saved. Check the vehicle and weigh again.");
                var now = _dateTimeProvider.Now;
                WeighTransactionBagDetail detail;
                int? finalBagCount;
                if (entity.BagLines.Count > 0 || command.BagLines.Count > 0)
                {
                    if (command.BagCount.HasValue && entity.BagCount.HasValue && command.BagCount != entity.BagCount)
                        throw new SecondWeightValidationException("The Bag Count entered during First Weight cannot be changed.");

                    if (command.BagLines.Any(x => x.BagId <= 0 || x.Count <= 0) ||
                        command.BagLines.Select(x => x.BagId).Distinct().Count() != command.BagLines.Count)
                        throw new SecondWeightValidationException("Bag lines require a valid Bag Type and positive count, without duplicates.");

                    if (entity.BagLines.Count == 0 &&
                        entity.BagCount is int firstWeightBagCount && firstWeightBagCount > 0 &&
                        command.BagLines.Sum(x => x.Count) != firstWeightBagCount)
                        throw new SecondWeightValidationException("The Bag Count entered during First Weight cannot be changed.");

                    foreach (var input in command.BagLines)
                    {
                        var bag = await _bagRepository.GetByIdAsync(input.BagId, txToken);
                        if (bag is null || !bag.IsActive)
                            throw new SecondWeightValidationException("A selected Bag Type is no longer active. Refresh and try again.");
                        if (entity.BagLines.Any(x => x.BagId == input.BagId))
                            throw new SecondWeightValidationException("This Bag Type was already entered during First Weight.");
                        entity.AddBagLine(WeighTransactionBagLine.Create(entity.Id, bag, input.Count, false, now));
                    }

                    try
                    {
                        detail = WeighTransactionBagDetail.CreateFromLines(
                            entity.Id, entity.FirstWeight, capturedWeight, entity.BagLines,
                            command.QualityDeductionMode, command.QualityDeductionPercentage,
                            command.QualityDeductionQuantityKilograms, now);
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                    {
                        throw new SecondWeightValidationException(ex.Message);
                    }
                    finalBagCount = detail.BagCount;
                }
                else
                {
                    finalBagCount = ResolveBagCount(entity.BagCount, command.BagCount);
                    if (finalBagCount.GetValueOrDefault() == 0)
                    {
                        // Bag / packing material is optional: no bag lines and no bag count = Bag Deduction 0 kg.
                        // Quality deduction stays optional (None = 0 kg) and is calculated as usual when chosen.
                        try
                        {
                            detail = WeighTransactionBagDetail.CreateWithoutBags(
                                entity.Id, entity.FirstWeight, capturedWeight,
                                command.QualityDeductionMode, command.QualityDeductionPercentage,
                                command.QualityDeductionQuantityKilograms, now);
                        }
                        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                        {
                            throw new SecondWeightValidationException(ex.Message);
                        }
                        finalBagCount = 0;
                    }
                    else
                    {
                        if (command.QualityDeductionMode != QualityDeductionMode.None)
                            throw new SecondWeightValidationException("Select a Bag Type before applying quality deduction.");

                        var activeBag = await _bagRepository.GetActiveAsync(txToken);
                        if (activeBag is null)
                            throw new SecondWeightValidationException("Select an active Bag Type for this legacy Bag Count before final save.");
                        detail = WeighTransactionBagDetail.Create(
                            entity.Id, entity.FirstWeight, capturedWeight, finalBagCount, activeBag, now);
                    }
                }

                entity.UpdatePendingCommercialDetails(finalPurchaseOrderNumber, finalBagCount);
                entity.CompleteSecondWeight(capturedWeight, currentUser.UserId, command.AppendRemarks, now);
                entity.SetModified(currentUser.Username, now);

                await _bagDetailRepository.AddAsync(detail, txToken);

                // Gate Pass transactions use the Gate Pass gross/tare jobs instead of the legacy completed-transaction post.
                var erpOutboxQueued = _erpOutboxService is not null && !entity.HasGatePass &&
                    await _erpOutboxService.QueueCompletedTransactionAsync(entity, detail, txToken);

                var gatePassTareQueued = false;
                if (entity.HasGatePass && _gatePassSyncService is not null)
                {
                    // Committed together with the completed weighing: neither exists without the other.
                    await _gatePassSyncService.QueueTareAsync(entity, txToken);
                    gatePassTareQueued = true;
                }

                await AddAuditAsync(
                    currentUser.UserId,
                    "COMPLETE_SECOND_WEIGHT",
                    $"Completed transaction {entity.TransactionNumber}",
                    null,
                    entity.TransactionNumber,
                    txToken);

                await AddAuditAsync(
                    currentUser.UserId,
                    "CREATE_TRANSACTION_BAG_DETAIL",
                    $"Created bag snapshot for transaction {entity.TransactionNumber}",
                    null,
                    $"BagCount={detail.BagCount}; BagCode={detail.BagCodeSnapshot}; ScaleNet={detail.ScaleNetWeightKilograms}; Deduction={detail.BagDeductionKilograms}; FinalNet={detail.FinalNetWeightKilograms}",
                    txToken);

                if (gatePassTareQueued)
                {
                    await AddAuditAsync(
                        currentUser.UserId,
                        "QUEUE_ERP_GATEPASS_TARE",
                        $"Queued ERP tare for Gate Pass {entity.GatePassNumber} (transaction {entity.TransactionNumber})",
                        null,
                        entity.TransactionNumber,
                        txToken);
                }

                if (erpOutboxQueued)
                {
                    await AddAuditAsync(
                        currentUser.UserId,
                        "QUEUE_ERP_TRANSACTION_SYNC",
                        $"Queued ERP sync for completed transaction {entity.TransactionNumber}",
                        null,
                        entity.TransactionNumber,
                        txToken);
                }

                completed = entity;
            }, cancellationToken);

            if (completed is null)
                return Result<SecondWeightCoreSaveResult>.Failure("Could not save the weight. Please try again.");

            return Result<SecondWeightCoreSaveResult>.Success(
                new SecondWeightCoreSaveResult(completed.Id, completed.TransactionNumber));
        }
        catch (SecondWeightValidationException ex)
        {
            _unitOfWork.ClearChanges();
            return Result<SecondWeightCoreSaveResult>.Failure(ex.Message);
        }
        catch (ArgumentOutOfRangeException ex) when (ex.Message.Contains("Bag Count", StringComparison.OrdinalIgnoreCase))
        {
            _unitOfWork.ClearChanges();
            return Result<SecondWeightCoreSaveResult>.Failure("Bag Count cannot be negative.");
        }
        catch (ArgumentException ex) when (ex.Message.Contains("Purchase order", StringComparison.OrdinalIgnoreCase))
        {
            _unitOfWork.ClearChanges();
            return Result<SecondWeightCoreSaveResult>.Failure("PO Number cannot exceed 100 characters.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Final net weight", StringComparison.OrdinalIgnoreCase))
        {
            _unitOfWork.ClearChanges();
            return Result<SecondWeightCoreSaveResult>.Failure("The calculated Final Net Weight cannot be negative. Verify the Bag Count and active Bag weight.");
        }
        catch (Exception ex)
        {
            var failureKind = _databaseFailureClassifier.Classify(ex);
            var message = failureKind == DatabaseFailureKind.ConcurrencyConflict || IsDbUpdateConcurrencyException(ex)
                ? "This transaction changed after it was loaded. The latest information has been refreshed."
                : "Could not save the weight. Please check the database connection and try again. The application will remain open.";

            _unitOfWork.ClearChanges();

            await LogExceptionAsync(
                ex,
                "Complete second weight persistence failed",
                nameof(CompleteSecondWeightAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(CompleteSecondWeightAsync),
                    TransactionNumber = command.TransactionNumber,
                    VehicleNumber = command.VehicleNumber
                }.Add("BagCount", command.BagCount)
                 .Add("PurchaseOrderNumber", command.PurchaseOrderNumber));

            return Result<SecondWeightCoreSaveResult>.Failure(message);
        }
    }

    public async Task<Result> CancelTransactionAsync(
    CancelTransactionCommand command,
    CancellationToken cancellationToken = default)
    {
        try
        {
            var currentUser = _userContext.GetCurrentUser();
            if (!currentUser.IsAuthenticated)
            {
                await AuditBusinessFailureAsync(
                    null,
                    "UNAUTHENTICATED_TRANSACTION_ATTEMPT",
                    "Unauthenticated user attempted to cancel a transaction.",
                    null,
                    command.TransactionNumber,
                    cancellationToken);
                return Result.Failure("User is not authenticated.");
            }

            // Cancelling a weighed truck is an Admin / Super Admin decision. The Admin screen hides the
            // button from Operators, but enforcement belongs here.
            if (!AccessPolicy.IsAdminOrAbove(currentUser))
            {
                await AuditBusinessFailureAsync(
                    currentUser.UserId,
                    "UNAUTHORIZED_TRANSACTION_CANCEL",
                    "A user without Admin rights attempted to cancel a transaction.",
                    command.TransactionNumber,
                    null,
                    cancellationToken);
                return Result.Failure(AccessPolicy.AdminOrSuperAdminMessage);
            }

            var entity = await _transactionRepository.GetByTransactionNumberAsync(command.TransactionNumber, cancellationToken);
            if (entity is null)
                return Result.Failure("Transaction not found.");

            if (entity.Status != TransactionStatus.Pending)
                return Result.Failure("Only pending (1st weight) transactions can be cancelled.");

            entity.Cancel(command.Reason);

            await AddAuditAsync(
                currentUser.UserId,
                "CANCEL_TRANSACTION",
                $"Cancelled transaction {entity.TransactionNumber}",
                null,
                command.Reason,
                cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Cancel transaction failed", nameof(CancelTransactionAsync), cancellationToken);
            return Result.Failure("Transaction could not be cancelled. The error was logged for Super Admin review.");
        }
    }

    public async Task<Result<WeighTransactionDto>> GetPendingForSecondWeightAsync(
        long transactionId,
        CancellationToken cancellationToken = default)
    {
        if (transactionId <= 0)
            return Result<WeighTransactionDto>.Failure("Select a valid pending transaction.");

        var transaction = await _transactionRepository.GetByIdReadOnlyAsync(transactionId, cancellationToken);
        if (transaction is null || transaction.Status != TransactionStatus.Pending)
        {
            return Result<WeighTransactionDto>.Failure(
                "This transaction is no longer pending.");
        }

        return Result<WeighTransactionDto>.Success(
            await MapPendingTransactionAsync(transaction, cancellationToken));
    }

    public async Task<WeighTransactionDto?> GetPendingTransactionByVehicleNumberAsync(
    string vehicleNumber,
    CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleNumber))
            return null;

        var normalizedVehicleNumber = vehicleNumber.Trim().ToUpperInvariant();

        var pending = await _transactionRepository.GetPendingByVehicleNumberAsync(
            normalizedVehicleNumber,
            cancellationToken);

        if (pending is null)
            return null;

        return await MapPendingTransactionAsync(pending, cancellationToken);
    }

    private async Task<WeighTransactionDto> MapPendingTransactionAsync(
        WeighTransaction pending,
        CancellationToken cancellationToken)
    {
        var supplier = await _supplierRepository.GetByIdAsync(pending.SupplierId, cancellationToken);
        var material = await _materialRepository.GetByIdAsync(pending.MaterialId, cancellationToken);

        var transporter = pending.TransporterId.HasValue
            ? await _transporterRepository.GetByIdAsync(pending.TransporterId.Value, cancellationToken)
            : null;

        var driver = pending.DriverId.HasValue
            ? await _driverRepository.GetByIdAsync(pending.DriverId.Value, cancellationToken)
            : null;

        return new WeighTransactionDto
        {
            Id = pending.Id,
            TransactionNumber = pending.TransactionNumber,
            VehicleNumber = pending.VehicleNumber,
            DirectionType = pending.DirectionType,
            Status = pending.Status,

            SupplierId = pending.SupplierId,
            MaterialId = pending.MaterialId,
            TransporterId = pending.TransporterId,

            SupplierName = pending.SupplierNameSnapshot ?? supplier?.Name ?? string.Empty,
            MaterialName = pending.MaterialNameSnapshot ?? material?.Name ?? string.Empty,
            TransporterName = transporter?.Name,
            GatePassNumber = pending.GatePassNumber,
            ErpFlow = pending.ErpFlow,
            ErpOperationCode = pending.ErpOperationCode,
            ErpDocumentKind = pending.ErpDocumentKind,
            ErpRecordNumber = pending.ErpRecordNumber,
            TransferNumber = pending.TransferNumber,

            DriverId = pending.DriverId,
            DriverName = pending.DriverName ?? driver?.Name,
            JobNo = pending.JobNo,
            PurchaseOrderNumber = pending.PurchaseOrderNumber,
            BagCount = pending.BagCount,
            BagLines = pending.BagLines.Select(x => new TransactionBagLineDto(
                x.BagId, x.BagCodeSnapshot, x.BagNameSnapshot, x.Count,
                x.BagUnitWeightGrams, x.DeductionKilograms, x.IsFirstWeightLine)).ToArray(),

            FirstWeight = pending.FirstWeight,
            FirstWeightDateTimeUtc = pending.FirstWeightDateTimeUtc,
            SecondWeight = pending.SecondWeight,
            SecondWeightDateTimeUtc = pending.SecondWeightDateTimeUtc,
            NetWeight = pending.NetWeight,

            IsFirstWeightPrinted = pending.IsFirstWeightPrinted,
            IsManualEntry = pending.IsManualEntry,
            OperatorId = pending.OperatorId,

            PrintMode = pending.PrintMode,
            Remarks = pending.Remarks.Select(x => new TransactionRemarkDto
            {
                Id = x.Id,
                Text = x.Text,
                IsInitial = x.IsInitial,
                CreatedAtUtc = x.CreatedAtUtc
            }).ToArray(),
            Snapshots = pending.Snapshots.Select(x => new WeightSnapshotDto
            {
                Id = x.Id,
                WeighStage = x.WeighStage,
                Cam1ImagePath = x.Cam1ImagePath,
                Cam2ImagePath = x.Cam2ImagePath,
                Cam3ImagePath = x.Cam3ImagePath,
                Cam4ImagePath = x.Cam4ImagePath
            }).ToArray(),
            PdfLogs = pending.PdfLogs.Select(x => new PdfLogDto
            {
                Id = x.Id,
                FilePath = x.FilePath
            }).ToArray()
        };
    }

    //public async Task<IReadOnlyCollection<WeighTransactionDto>> SearchAsync(
    //string? vehicleNumber,
    //TransactionStatus? status,
    //CancellationToken cancellationToken = default)
    //{
    //    var query = await _transactionRepository.QueryAsync(cancellationToken);

    //    if (!string.IsNullOrWhiteSpace(vehicleNumber))
    //        query = query.Where(x => x.VehicleNumber.Contains(vehicleNumber));

    //    if (status.HasValue)
    //        query = query.Where(x => x.Status == status.Value);

    //    return query
    //        .OrderByDescending(x => x.FirstWeightDateTimeUtc)
    //        .Select(x => x.ToDto())
    //        .ToList();
    //}

    private async Task TryQueueMobileSyncAsync(
    MobileTransactionSyncDto dto,
    WeighTransaction entity,
    string methodName,
    CancellationToken cancellationToken)
    {
        try
        {
            await _mobileSyncQueueService.EnqueueAsync(dto, cancellationToken);
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "Mobile sync queue enqueue failed",
                methodName,
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = methodName,
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                });
        }
    }

    /// <summary>Default row limit for the Transactions/PDF grids: the newest rows, limited by the database query.</summary>
    public const int DefaultSearchLimit = 500;

    public async Task<IReadOnlyList<WeighTransactionDto>> SearchAsync(
    string? vehicleNumber,
    TransactionStatus? status,
    CancellationToken cancellationToken = default,
    int take = DefaultSearchLimit)
    {
        var entities = await _transactionRepository.SearchAsync(
            vehicleNumber, status, cancellationToken, Math.Clamp(take, 1, 2000));

        return entities
            .Select(x => x.ToDto())
            .ToList();
    }



    public async Task<Result> AppendRemarkAsync(
        AppendTransactionRemarkCommand command,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var authenticated = AccessPolicy.RequireOperationalUser(_userContext);
            if (!authenticated.IsSuccess)
                return authenticated;

            var entity = await _transactionRepository.GetByTransactionNumberAsync(command.TransactionNumber, cancellationToken);
            if (entity is null)
                return Result.Failure("Transaction not found.");

            // Remarks feed ticket reprints; a completed or cancelled record must not change afterwards.
            if (!entity.IsPending())
                return Result.Failure("Remarks can only be added to a pending transaction.");

            entity.AppendRemark(command.Remark, _dateTimeProvider.Now);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return Result.Success();
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Append transaction remark failed", nameof(AppendRemarkAsync), cancellationToken);
            return Result.Failure("Transaction remark could not be saved. The error was logged for Super Admin review.");
        }
    }

    public async Task<Result<WeighTransactionDto>> GetPendingByVehicleAsync(
        string vehicleNumber,
        CancellationToken cancellationToken = default)
    {
        var entity = await _transactionRepository.GetPendingByVehicleNumberAsync(vehicleNumber, cancellationToken);
        return entity is null
            ? Result<WeighTransactionDto>.Failure("Pending transaction not found.")
            : Result<WeighTransactionDto>.Success(entity.ToDto());
    }

    public async Task<Result<WeighTransactionDto>> GetByTransactionNumberAsync(
        string transactionNumber,
        CancellationToken cancellationToken = default)
    {
        var entity = await _transactionRepository.GetByTransactionNumberAsync(transactionNumber, cancellationToken);
        return entity is null
            ? Result<WeighTransactionDto>.Failure("Transaction not found.")
            : Result<WeighTransactionDto>.Success(entity.ToDto());
    }

    public async Task<Result<CheckVehicleEntryStateResponse>> CheckVehicleEntryStateAsync(
        string vehicleNumber,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var currentWeight = await _indicatorReader.GetCurrentWeightAsync(cancellationToken);

            // This context lives as long as the Operator window; drop tracked copies so the pending state is read fresh.
            _unitOfWork.ClearChanges();
            // LOCAL database first: an open transaction (First Weight saved, Second Weight not yet) decides the route before
            // any ERP lookup or new First Weight can happen. The ERP is never asked here.
            var pending = await _transactionRepository.GetPendingByVehicleNumberAsync(vehicleNumber, cancellationToken);
            var open = new List<WeighTransaction>();
            if (pending is not null)
            {
                var all = await _transactionRepository.GetPendingListByVehicleNumberAsync(vehicleNumber, cancellationToken);
                open.AddRange(all is { Count: > 0 } ? all : new[] { pending });
            }

            var syncStates = await GetErpSyncStatesSafeAsync(
                open.Where(x => x.HasGatePass).Select(x => x.Id).ToArray(), cancellationToken);

            return Result<CheckVehicleEntryStateResponse>.Success(new CheckVehicleEntryStateResponse
            {
                VehicleNumber = vehicleNumber.Trim().ToUpperInvariant(),
                IsDeckEmpty = Math.Abs(currentWeight) <= 0.5m,
                CurrentWeight = currentWeight,
                HasPendingTransaction = open.Count > 0,
                // Only an unambiguous single match is handed on as "the" transaction; several must be chosen by the operator.
                PendingTransactionId = open.Count == 1 ? open[0].Id : null,
                PendingTransactionNumber = open.Count == 1 ? open[0].TransactionNumber : null,
                PendingTransactions = open.Select(x => new PendingTransactionListItemDto
                {
                    Id = x.Id,
                    TransactionNumber = x.TransactionNumber,
                    VehicleNumber = x.VehicleNumber,
                    FirstWeight = x.FirstWeight,
                    FirstWeightDateTimeUtc = x.FirstWeightDateTimeUtc,
                    GatePassNumber = x.GatePassNumber,
                    ErpFlow = x.ErpFlow,
                    ErpRecordNumber = x.ErpRecordNumber,
                    ErpSyncState = x.HasGatePass
                        ? syncStates.TryGetValue(x.Id, out var state) ? state : ErpSyncStateText.Pending
                        : ErpSyncStateText.NotApplicable
                }).ToList()
            });
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Check vehicle entry state failed", nameof(CheckVehicleEntryStateAsync), cancellationToken);
            return Result<CheckVehicleEntryStateResponse>.Failure("Vehicle entry state could not be checked. The error was logged for Super Admin review.");
        }
    }

    private async Task<Result<decimal>> ResolveValidatedWeightAsync(
    decimal? manualWeight,
    bool isManualEntry,
    CancellationToken cancellationToken)
    {
        var indicatorSetting = await _indicatorSettingRepository.GetActiveAsync(cancellationToken);
        if (indicatorSetting is null)
            return Result<decimal>.Failure("Indicator settings not configured.");

        decimal finalWeight;

        if (isManualEntry)
        {
            if (!manualWeight.HasValue)
                return Result<decimal>.Failure("Manual weight is required.");

            if (manualWeight.Value <= 0)
                return Result<decimal>.Failure("Weight must be greater than zero.");

            finalWeight = decimal.Round(manualWeight.Value, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            var reading = await _indicatorReader.GetCurrentReadingAsync(cancellationToken);
            var maxReadingAge = TimeSpan.FromMilliseconds(Math.Max(indicatorSetting.MaxReadingAgeMilliseconds, 500));

            if (!reading.IsOnline || reading.HealthStatus != IndicatorHealthStatus.Online)
            {
                await AddHardwareLogSafeAsync(
                    HardwareActionType.Faulted,
                    $"Rejected weight capture because indicator is {reading.HealthStatus}.",
                    cancellationToken);
                return Result<decimal>.Failure("Indicator is offline or not healthy. Please wait for reconnect before saving.");
            }

            if (!reading.IsFresh(maxReadingAge))
            {
                await AddHardwareLogSafeAsync(
                    HardwareActionType.StaleReading,
                    $"Rejected stale indicator reading from {reading.ReceivedAtUtc:O}.",
                    cancellationToken);
                return Result<decimal>.Failure("Indicator reading is stale. Please wait for a fresh stable reading.");
            }

            if (!reading.IsStable)
                return Result<decimal>.Failure("Weight is unstable. Please wait until the reading stabilizes.");

            if (reading.Weight <= 0)
                return Result<decimal>.Failure("Indicator weight must be greater than zero.");

            finalWeight = decimal.Round(reading.Weight, 2, MidpointRounding.AwayFromZero);
        }

        if (finalWeight <= 0)
            return Result<decimal>.Failure("Weight must be greater than zero.");

        if (finalWeight < indicatorSetting.MinAllowedWeight)
            return Result<decimal>.Failure(
                $"Weight is below the minimum allowed weighbridge limit ({indicatorSetting.MinAllowedWeight:N2} kg).");

        if (finalWeight > indicatorSetting.MaxAllowedWeight)
            return Result<decimal>.Failure(
                $"Weight exceeds the maximum allowed weighbridge limit ({indicatorSetting.MaxAllowedWeight:N2} kg).");

        return Result<decimal>.Success(finalWeight);
    }


    private async Task<IReadOnlyCollection<string>> CaptureSnapshotsSafeAsync(
        string transactionNumber,
        int weighStage,
        CancellationToken cancellationToken)
    {
        var cameras = await _cameraSettingRepository.GetActiveAsync(cancellationToken);
        if (!cameras.Any())
            return Array.Empty<string>();

        return await _cameraService.CaptureSnapshotsAsync(transactionNumber, weighStage, cancellationToken);
    }

    private async Task<bool> IsFeatureEnabledAsync(FeatureToggleType feature, CancellationToken cancellationToken)
    {
        var toggle = await _serviceToggleRepository.GetByFeatureAsync(feature, cancellationToken);
        return toggle?.IsEnabled == true;
    }

    private async Task<Result<FirstWeightCoreSaveResult>> SaveFirstWeightCoreAsync(
        CreateFirstWeightCommand command,
        CurrentUser currentUser,
        decimal capturedWeight,
        string? validatedJobNo,
        string? supplierName,
        string? materialName,
        bool allowMasterDataRetry,
        CancellationToken cancellationToken,
        GatePassVerification? gatePass = null)
    {
        try
        {
            WeighTransaction? entity = null;
            Supplier? supplier = null;
            Material? material = null;
            var supplierCreated = false;
            var materialCreated = false;

            await _unitOfWork.ExecuteInTransactionAsync(async txToken =>
            {
                var now = _dateTimeProvider.Now;

                var supplierResolution = await ResolveSupplierForFirstWeightAsync(
                    command.SupplierId,
                    supplierName,
                    currentUser.Username,
                    now,
                    txToken,
                    placeholderForUnknownName: gatePass is not null);
                supplier = supplierResolution?.Entity;
                supplierCreated = supplierResolution?.WasCreated == true;

                if (supplier is null || !supplier.IsActive)
                    throw new FirstWeightValidationException("Supplier not found or inactive.");

                var materialResolution = await ResolveMaterialForFirstWeightAsync(
                    command.MaterialId,
                    materialName,
                    currentUser.Username,
                    now,
                    txToken,
                    placeholderForUnknownName: gatePass is not null);
                material = materialResolution?.Entity;
                materialCreated = materialResolution?.WasCreated == true;

                if (material is null || !material.IsActive)
                    throw new FirstWeightValidationException("Material not found or inactive.");

                // New lookup rows need database-generated IDs before the transaction row is built.
                // This SaveChanges remains inside the same database transaction.
                if (supplier.Id <= 0 || material.Id <= 0)
                    await _unitOfWork.SaveChangesAsync(txToken);

                entity = WeighTransaction.CreateFirstWeight(
                    command.TransactionNumber,
                    command.VehicleNumber,
                    command.DirectionType,
                    supplier.Id,
                    material.Id,
                    command.TransporterId,
                    command.DriverId,
                    command.DriverName,
                    capturedWeight,
                    command.IsManualEntry,
                    currentUser.UserId,
                    command.Remarks,
                    command.PrintMode,
                    now,
                    validatedJobNo,
                    NormalizePurchaseOrderNumber(command.PurchaseOrderNumber),
                    command.BagLines.Count > 0 ? command.BagLines.Sum(x => x.Count) : command.BagCount);
                entity.SetCreated(currentUser.Username, now);

                if (command.DirectionOptionId.HasValue &&
                    !string.IsNullOrWhiteSpace(command.DirectionOptionName))
                {
                    entity.SetDirectionOption(
                        command.DirectionOptionId.Value,
                        command.DirectionOptionName);
                }

                // Names printed on tickets/reprints are kept on the transaction itself (no ERP or master-data lookup later).
                // Gate Pass transactions keep the ERP (or operator) names exactly as given; a placeholder master row may sit behind them.
                entity.SetPartySnapshots(
                    gatePass is not null ? supplierName ?? supplier.Name : supplier.Name,
                    gatePass is not null ? materialName ?? material.Name : material.Name);

                if (gatePass is not null)
                {
                    var alreadyUsedBy = await _transactionRepository.FindActiveTransactionNumberForGatePassAsync(
                        gatePass.GatePassNumber, gatePass.ErpRecordNumber, txToken);
                    if (alreadyUsedBy is not null)
                        throw new FirstWeightValidationException(
                            $"Gate Pass {gatePass.GatePassNumber} already has weighing transaction {alreadyUsedBy}. A Gate Pass is weighed once.");

                    entity.AttachGatePass(
                        gatePass.GatePassNumber,
                        gatePass.DocumentKind,
                        gatePass.ErpFlow,
                        gatePass.OperationCode,
                        gatePass.ErpRecordNumber,
                        gatePass.TransferNumber);
                }

                await _transactionRepository.AddAsync(entity, txToken);

                if (gatePass is not null)
                {
                    // The weighing and its gross ERP job commit together, or neither does. The identity value is needed
                    // for the job's reference, so this save stays inside the same database transaction.
                    await _unitOfWork.SaveChangesAsync(txToken);
                    await _gatePassSyncService!.QueueGrossAsync(entity, txToken);
                }

                if (command.BagLines.Count > 0)
                {
                    await _unitOfWork.SaveChangesAsync(txToken);
                    foreach (var input in command.BagLines)
                    {
                        var bag = await _bagRepository.GetByIdAsync(input.BagId, txToken);
                        if (bag is null || !bag.IsActive)
                            throw new FirstWeightValidationException("A selected Bag Type is no longer active. Refresh and try again.");
                        entity.AddBagLine(WeighTransactionBagLine.Create(entity.Id, bag, input.Count, true, now));
                    }
                }

                await AddAuditAsync(
                    currentUser.UserId,
                    "CREATE_FIRST_WEIGHT",
                    $"Created first weight for {entity.TransactionNumber}",
                    null,
                    entity.TransactionNumber,
                    txToken);
            }, cancellationToken);

            if (entity is null || supplier is null || material is null)
                return Result<FirstWeightCoreSaveResult>.Failure("First weight could not be saved. Please try again.");

            return Result<FirstWeightCoreSaveResult>.Success(
                new FirstWeightCoreSaveResult(entity, supplier, material, supplierCreated, materialCreated));
        }
        catch (FirstWeightValidationException ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Create first weight validation failed",
                nameof(CreateFirstWeightAsync),
                cancellationToken,
                BuildFirstWeightLogContext(command, supplierName, materialName));

            return Result<FirstWeightCoreSaveResult>.Failure(ex.Message);
        }
        catch (Exception ex) when (allowMasterDataRetry && IsSupplierOrMaterialDuplicateFailure(ex))
        {
            // Another operator may have inserted the same logical name after our lookup.
            // Clear failed tracked entities, re-query the winner, and retry the whole transaction once.
            _unitOfWork.ClearChanges();
            return await SaveFirstWeightCoreAsync(
                command,
                currentUser,
                capturedWeight,
                validatedJobNo,
                supplierName,
                materialName,
                allowMasterDataRetry: false,
                cancellationToken,
                gatePass);
        }
        catch (Exception ex)
        {
            var failureKind = _databaseFailureClassifier.Classify(ex);
            var message = failureKind switch
            {
                DatabaseFailureKind.DuplicatePendingVehicle => "A pending transaction already exists for this vehicle.",
                DatabaseFailureKind.DuplicateTransactionNumber => "This transaction number was already used. Please generate a new transaction number and try again.",
                DatabaseFailureKind.DuplicateSupplierName => "Supplier already exists. Please select it from the list and try again.",
                DatabaseFailureKind.DuplicateMaterialName => "Material already exists. Please select it from the list and try again.",
                DatabaseFailureKind.DuplicateMaterialCode => "A Material with the generated code already exists. Please select it or ask an Admin to create a distinct code.",
                DatabaseFailureKind.ConcurrencyConflict => "This transaction was updated by another operation. Please refresh and try again.",
                _ => "Could not save first weight. The software will remain open."
            };

            _unitOfWork.ClearChanges();

            await LogExceptionAsync(
                ex,
                "Create first weight persistence failed",
                nameof(CreateFirstWeightAsync),
                cancellationToken,
                BuildFirstWeightLogContext(command, supplierName, materialName));

            if (failureKind == DatabaseFailureKind.DuplicatePendingVehicle)
            {
                await AuditBusinessFailureAsync(
                    currentUser.UserId,
                    "DUPLICATE_PENDING_VEHICLE",
                    $"Rejected duplicate pending transaction for vehicle {command.VehicleNumber}.",
                    command.TransactionNumber,
                    command.VehicleNumber,
                    cancellationToken);
            }

            return Result<FirstWeightCoreSaveResult>.Failure(message);
        }
    }

    private async Task RefreshMasterDataCacheAfterFirstWeightAsync(
        bool supplierCreated,
        bool materialCreated,
        ICollection<string> warnings)
    {
        if (supplierCreated)
        {
            var warning = await RefreshSupplierCacheAfterCommitAsync(nameof(CreateFirstWeightAsync));
            if (warning is not null)
                warnings.Add(warning);
        }

        if (materialCreated)
        {
            var warning = await RefreshMaterialCacheAfterCommitAsync(nameof(CreateFirstWeightAsync));
            if (warning is not null)
                warnings.Add(warning);
        }
    }

    private async Task<string?> RefreshSupplierCacheAfterCommitAsync(string operation)
    {
        if (_masterDataCache is null)
            return null;

        try
        {
            await _masterDataCache.RefreshSuppliersAsync(CancellationToken.None);
            return null;
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "Supplier lookup cache refresh failed after commit",
                operation,
                CancellationToken.None,
                new ExceptionLogContext { MethodName = operation });
            return "The Supplier lookup was saved but could not be refreshed. Use Refresh before the next weighing operation.";
        }
    }

    private async Task<string?> RefreshMaterialCacheAfterCommitAsync(string operation)
    {
        if (_masterDataCache is null)
            return null;

        try
        {
            await _masterDataCache.RefreshMaterialsAsync(CancellationToken.None);
            return null;
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "Material lookup cache refresh failed after commit",
                operation,
                CancellationToken.None,
                new ExceptionLogContext { MethodName = operation });
            return "The Material lookup was saved but could not be refreshed. Use Refresh before the next weighing operation.";
        }
    }

    private async Task<ResolvedSupplier?> ResolveSupplierForFirstWeightAsync(
        int supplierId,
        string? supplierName,
        string createdBy,
        DateTime now,
        CancellationToken cancellationToken,
        bool placeholderForUnknownName = false)
    {
        if (!string.IsNullOrWhiteSpace(supplierName))
        {
            var existing = await _supplierRepository.GetByNameAsync(supplierName, cancellationToken);
            if (existing is not null)
                return new ResolvedSupplier(existing, WasCreated: false);

            if (placeholderForUnknownName)
            {
                // A Gate Pass partner name is kept on the transaction (snapshot). It never creates a supplier master record:
                // an unknown name uses one fixed placeholder supplier.
                var placeholder = await _supplierRepository.GetByCodeAsync(GatePassPlaceholders.Code, cancellationToken);
                if (placeholder is not null)
                    return new ResolvedSupplier(placeholder, WasCreated: false);

                placeholder = new Supplier(GatePassPlaceholders.Code, GatePassPlaceholders.SupplierName, address: null, contact: null);
                placeholder.SetCreated(createdBy, now);
                await _supplierRepository.AddAsync(placeholder, cancellationToken);
                return new ResolvedSupplier(placeholder, WasCreated: true);
            }

            var supplier = new Supplier(supplierName, address: null, contact: null);
            if (await _supplierRepository.GetByCodeAsync(supplier.Code, cancellationToken) is not null)
                throw new FirstWeightValidationException(
                    "A Supplier with the generated code already exists. Please select it or ask an Admin to create a distinct code.");
            supplier.SetCreated(createdBy, now);
            await _supplierRepository.AddAsync(supplier, cancellationToken);
            return new ResolvedSupplier(supplier, WasCreated: true);
        }

        if (supplierId <= 0)
            return null;

        var selectedSupplier = await _supplierRepository.GetByIdAsync(supplierId, cancellationToken);
        return selectedSupplier is null
            ? null
            : new ResolvedSupplier(selectedSupplier, WasCreated: false);
    }

    private async Task<ResolvedMaterial?> ResolveMaterialForFirstWeightAsync(
        int materialId,
        string? materialName,
        string createdBy,
        DateTime now,
        CancellationToken cancellationToken,
        bool placeholderForUnknownName = false)
    {
        if (!string.IsNullOrWhiteSpace(materialName))
        {
            var existing = await _materialRepository.GetByNameAsync(materialName, cancellationToken);
            if (existing is not null)
                return new ResolvedMaterial(existing, WasCreated: false);

            if (placeholderForUnknownName)
            {
                var placeholder = await _materialRepository.GetByCodeAsync(GatePassPlaceholders.Code, cancellationToken);
                if (placeholder is not null)
                    return new ResolvedMaterial(placeholder, WasCreated: false);

                placeholder = new Material(GatePassPlaceholders.Code, GatePassPlaceholders.MaterialName, Material.LocalDefaultMaterialType);
                placeholder.SetCreated(createdBy, now);
                await _materialRepository.AddAsync(placeholder, cancellationToken);
                return new ResolvedMaterial(placeholder, WasCreated: true);
            }

            var material = new Material(materialName, Material.LocalDefaultMaterialType);
            if (await _materialRepository.GetByCodeAsync(material.Code, cancellationToken) is not null)
                throw new FirstWeightValidationException(
                    "A Material with the generated code already exists. Please select it or ask an Admin to create a distinct code.");
            material.SetCreated(createdBy, now);
            await _materialRepository.AddAsync(material, cancellationToken);
            return new ResolvedMaterial(material, WasCreated: true);
        }

        if (materialId <= 0)
            return null;

        var selectedMaterial = await _materialRepository.GetByIdAsync(materialId, cancellationToken);
        return selectedMaterial is null
            ? null
            : new ResolvedMaterial(selectedMaterial, WasCreated: false);
    }

    /// <summary>
    /// The command the save really uses when a Gate Pass is verified: direction from the ERP flow mapping, and any
    /// supplier / material / driver the ERP supplied (those cannot be altered locally). Values the ERP did not supply stay
    /// as the operator entered them.
    /// </summary>
    private static CreateFirstWeightCommand ApplyGatePassToCommand(CreateFirstWeightCommand command, GatePassVerification gatePass)
    {
        var erpSupplier = NormalizeLookupName(gatePass.SupplierName);
        var erpMaterial = NormalizeLookupName(gatePass.Material);
        var erpDriver = NormalizeLookupName(gatePass.DriverName);

        return new CreateFirstWeightCommand
        {
            TransactionNumber = command.TransactionNumber,
            VehicleNumber = gatePass.VehicleNumber,
            DirectionType = gatePass.Direction,
            DirectionOptionId = null,
            DirectionOptionName = null,
            SupplierId = erpSupplier is null ? command.SupplierId : 0,
            SupplierName = erpSupplier ?? command.SupplierName,
            MaterialId = erpMaterial is null ? command.MaterialId : 0,
            MaterialName = erpMaterial ?? command.MaterialName,
            TransporterId = command.TransporterId,
            DriverId = command.DriverId,
            DriverName = erpDriver ?? command.DriverName,
            JobNo = command.JobNo,
            PurchaseOrderNumber = command.PurchaseOrderNumber,
            BagCount = command.BagCount,
            BagLines = command.BagLines,
            ManualWeight = command.ManualWeight,
            IsManualEntry = command.IsManualEntry,
            Remarks = command.Remarks,
            GatePassVerificationId = command.GatePassVerificationId,
            AutoPrintFirstWeight = command.AutoPrintFirstWeight,
            CaptureSnapshots = command.CaptureSnapshots,
            PrintMode = command.PrintMode
        };
    }

    private static string? NormalizeLookupName(string? value)
    {
        // Trim and collapse inner whitespace so "ABC  Traders" and "ABC Traders" are the same Supplier/Material.
        return string.IsNullOrWhiteSpace(value) ? null : MasterDataNormalizer.NormalizeName(value);
    }

    private bool IsSupplierOrMaterialDuplicateFailure(Exception exception)
    {
        var failureKind = _databaseFailureClassifier.Classify(exception);
        if (failureKind is DatabaseFailureKind.DuplicateSupplierName or DatabaseFailureKind.DuplicateMaterialName)
            return true;

        var text = exception.ToString();
        return text.Contains("IX_Suppliers_Name", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("IX_Materials_Name", StringComparison.OrdinalIgnoreCase);
    }

    private static ExceptionLogContext BuildFirstWeightLogContext(
        CreateFirstWeightCommand command,
        string? supplierName,
        string? materialName)
    {
        return new ExceptionLogContext
        {
            MethodName = nameof(CreateFirstWeightAsync),
            TransactionNumber = command.TransactionNumber,
            VehicleNumber = command.VehicleNumber
        }.Add("SupplierName", supplierName)
         .Add("SupplierId", command.SupplierId)
         .Add("MaterialName", materialName)
         .Add("MaterialId", command.MaterialId)
         .Add("FirstWeight", command.ManualWeight)
         .Add("Direction", command.DirectionType)
         .Add("JobNo", command.JobNo);
    }

    private sealed class FirstWeightValidationException : Exception
    {
        public FirstWeightValidationException(string message)
            : base(message)
        {
        }
    }

    private async Task AddHardwareLogSafeAsync(
        HardwareActionType actionType,
        string description,
        CancellationToken cancellationToken)
    {
        try
        {
            await _hardwareLogRepository.AddAsync(
                new HardwareLog("Indicator", actionType, description),
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _unitOfWork.ClearChanges();
        }
    }

    private async Task<Result> TrySaveTransactionStateAsync(
        WeighTransaction entity,
        string errorTitle,
        string methodName,
        string vehicleNumber,
        CancellationToken cancellationToken)
    {
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex)
        {
            if (IsDbUpdateConcurrencyException(ex))
            {
                _unitOfWork.ClearChanges();

                await LogExceptionAsync(
                    ex,
                    errorTitle,
                    methodName,
                    cancellationToken,
                    new ExceptionLogContext
                    {
                        MethodName = methodName,
                        TransactionNumber = entity.TransactionNumber,
                        VehicleNumber = vehicleNumber
                    });

                return Result.Failure("This transaction was updated by another operation. Please refresh and try again.");
            }

            var failureKind = _databaseFailureClassifier.Classify(ex);
            var message = failureKind switch
            {
                DatabaseFailureKind.DuplicatePendingVehicle => "A pending transaction already exists for this vehicle.",
                DatabaseFailureKind.DuplicateTransactionNumber => "This transaction number was already used. Please generate a new transaction number and try again.",
                DatabaseFailureKind.ConcurrencyConflict => "This transaction was updated by another operation. Please refresh and try again.",
                _ => null
            };

            _unitOfWork.ClearChanges();

            await LogExceptionAsync(
                ex,
                errorTitle,
                methodName,
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = methodName,
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = vehicleNumber
                });

            if (failureKind == DatabaseFailureKind.DuplicatePendingVehicle)
            {
                await AuditBusinessFailureAsync(
                    entity.OperatorId,
                    "DUPLICATE_PENDING_VEHICLE",
                    $"Rejected duplicate pending transaction for vehicle {vehicleNumber}.",
                    entity.TransactionNumber,
                    vehicleNumber,
                    cancellationToken);
            }

            return message is null
                ? Result.Failure("Transaction could not be saved. The error was logged for Super Admin review.")
                : Result.Failure(message);
        }
    }

    private static bool IsDbUpdateConcurrencyException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            if (current.GetType().Name == "DbUpdateConcurrencyException")
                return true;
        }

        return false;
    }

    private async Task<string?> TryCaptureAndSaveSnapshotsAsync(
        WeighTransaction entity,
        WeighStage weighStage,
        int weighStageNumber,
        CancellationToken cancellationToken)
    {
        try
        {
            var snapshotPaths = (await CaptureSnapshotsSafeAsync(
                entity.TransactionNumber,
                weighStageNumber,
                cancellationToken)).ToArray();

            if (snapshotPaths.Length == 0)
                return null;

            entity.AddSnapshot(new WeightSnapshot(
                weighStage,
                snapshotPaths.ElementAtOrDefault(0),
                snapshotPaths.ElementAtOrDefault(1),
                snapshotPaths.ElementAtOrDefault(2),
                snapshotPaths.ElementAtOrDefault(3)));

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Hardware.CameraFailed",
                nameof(TryCaptureAndSaveSnapshotsAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TryCaptureAndSaveSnapshotsAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                }.Add("WeighStage", weighStage));

            return weighStage == WeighStage.FirstWeight
                ? "First weight was saved, but camera capture failed."
                : "Transaction was saved, but camera capture failed.";
        }
    }

    private async Task TryCaptureAndSaveAnprSnapshotAsync(
        WeighTransaction entity,
        WeighStage weighStage,
        int weighStageNumber,
        CancellationToken cancellationToken)
    {
        if (_anprSnapshotService is null)
            return;

        try
        {
            var saved = await _anprSnapshotService.CaptureAndSaveDualAsync(
                entity.TransactionNumber,
                entity.VehicleNumber,
                weighStageNumber,
                _dateTimeProvider.Now,
                cancellationToken);

            if (!saved.HasAny)
                return;

            entity.AddSnapshot(new WeightSnapshot(weighStage, saved.FrontImagePath, saved.BackImagePath, null, null));
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Hardware.AnprSnapshotFailed",
                nameof(TryCaptureAndSaveAnprSnapshotAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TryCaptureAndSaveAnprSnapshotAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                }.Add("WeighStage", weighStage));
        }
    }

    private async Task AddAuditAsync(
        int? userId,
        string actionType,
        string description,
        string? oldValue,
        string? newValue,
        CancellationToken cancellationToken)
    {
        await _auditTrailRepository.AddAsync(
            new AuditTrail(userId, actionType, description, oldValue, newValue),
            cancellationToken);
    }

    private async Task AuditBusinessFailureAsync(
        int? userId,
        string actionType,
        string description,
        string? oldValue,
        string? newValue,
        CancellationToken cancellationToken)
    {
        try
        {
            await AddAuditAsync(userId, actionType, description, oldValue, newValue, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _unitOfWork.ClearChanges();
        }
    }

    private async Task LogExceptionAsync(
        Exception exception,
        string title,
        string source,
        CancellationToken cancellationToken,
        ExceptionLogContext? context = null)
    {
        try
        {
            var logContext = context ?? new ExceptionLogContext { MethodName = source };
            await _exceptionLogger.LogAsync(exception, title, source, logContext, cancellationToken);
        }
        catch
        {
            // Never let error reporting become the reason an operator workflow crashes.
        }
    }

    private static string? NormalizeJobNo(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? NormalizePurchaseOrderNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = value.Trim();
        if (normalized.Length > 100)
            throw new ArgumentException("Purchase order number cannot exceed 100 characters.", nameof(value));

        return normalized;
    }

    private static string? ResolvePurchaseOrderNumber(string? existing, string? incoming)
    {
        var normalizedExisting = NormalizePurchaseOrderNumber(existing);
        var normalizedIncoming = NormalizePurchaseOrderNumber(incoming);

        if (normalizedExisting is not null)
        {
            if (normalizedIncoming is not null &&
                !string.Equals(normalizedExisting, normalizedIncoming, StringComparison.Ordinal))
            {
                throw new SecondWeightValidationException("The PO Number entered during First Weight cannot be changed.");
            }

            return normalizedExisting;
        }

        return normalizedIncoming;
    }

    private static int? ResolveBagCount(int? existing, int? incoming)
    {
        ValidateBagCount(existing);
        ValidateBagCount(incoming);

        if (existing.HasValue)
        {
            if (incoming.HasValue && existing.Value != incoming.Value)
                throw new SecondWeightValidationException("The Bag Count entered during First Weight cannot be changed.");

            return existing.Value;
        }

        return incoming;
    }

    private static void ValidateBagCount(int? value)
    {
        if (value.HasValue && value.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Bag Count cannot be negative.");
    }

    private sealed class SecondWeightValidationException : Exception
    {
        public SecondWeightValidationException(string message)
            : base(message)
        {
        }
    }

    public async Task<Result> ReprintFirstWeightAsync(
    string transactionNumber,
    CancellationToken cancellationToken = default)
    {
        try
        {
            var authenticated = AccessPolicy.RequireOperationalUser(_userContext);
            if (!authenticated.IsSuccess)
                return authenticated;

            if (string.IsNullOrWhiteSpace(transactionNumber))
                return Result.Failure("Transaction number is required.");

            _unitOfWork.ClearChanges();

            var entity = await _transactionRepository.GetByTransactionNumberAsync(transactionNumber, cancellationToken);
            if (entity is null)
                return Result.Failure("Transaction not found.");

            var companyProfile = await _companyProfileRepository.GetAsync(cancellationToken);
            if (companyProfile is null)
                return Result.Failure("Company profile is not configured.");

            if (entity.PrintMode != TicketPrintMode.Split)
                return Result.Failure("First-weight reprint is available only for split ticket transactions.");

            var enqueue = await _outputJobService.EnqueueTicketPrintAsync(
                entity,
                TicketPrintLayout.SplitFirstPass,
                TicketPrintJobSource.ReprintFirstWeight,
                _userContext.GetCurrentUser().UserId,
                cancellationToken);

            return enqueue.IsSuccess
                ? Result.Success()
                : Result.Failure(enqueue.Error ?? "First-weight reprint could not be queued.");
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(ex, "Reprint first weight failed", nameof(ReprintFirstWeightAsync), cancellationToken);
            return Result.Failure("First-weight slip could not be reprinted. The error was logged for Super Admin review.");
        }
    }

    /// <summary>
    /// Admin "Reprint Final". A reprint is always a complete duplicate of the final ticket, whatever print mode
    /// the transaction was weighed with: the Split second-pass layout only prints values onto stationery that
    /// already carries the first-weight block and is not a reprint. The decision therefore lives in
    /// <see cref="ReprintDuplicateFullTicketAsync"/>, shared with the Operator reprint.
    /// </summary>
    public Task<Result> ReprintFinalTicketAsync(
        string transactionNumber,
        CancellationToken cancellationToken = default)
    {
        return ReprintDuplicateFullTicketAsync(transactionNumber, cancellationToken);
    }

    private async Task<string?> TrySaveFirstWeightPdfAsync(
        WeighTransaction entity,
        CompanyProfile companyProfile,
        IReadOnlyCollection<string> snapshotPaths,
        CancellationToken cancellationToken)
    {
        try
        {
            var pdfBytes = await _pdfGenerator.GenerateFirstWeightPdfAsync(
                new FirstWeightPdfModel
                {
                    CompanyProfile = companyProfile.ToDto(),
                    Transaction = entity.ToDto(),
                    SnapshotPaths = snapshotPaths
                },
                cancellationToken);

            var now = _dateTimeProvider.Now;
            var pdfPath = _filePathProvider.BuildPdfPath(entity.TransactionNumber, PdfVersionType.FirstWeightSlip, now);
            await _fileStorage.SaveFileAsync(pdfPath, pdfBytes, cancellationToken);
            entity.AddPdfLog(new PdfLog(pdfPath, PdfVersionType.FirstWeightSlip, now));
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Pdf.Failed",
                nameof(TrySaveFirstWeightPdfAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TrySaveFirstWeightPdfAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                });
            return "First weight was saved, but PDF auto-save failed.";
        }
    }

    private async Task<string?> TryEnqueuePdfGenerationAsync(
        WeighTransaction entity,
        PdfVersionType versionType,
        int? requestedByUserId,
        string warning,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _outputJobService.EnqueuePdfGenerationAsync(
                entity,
                versionType,
                requestedByUserId,
                cancellationToken);

            return result.IsSuccess ? null : warning;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Pdf.Failed",
                nameof(TryEnqueuePdfGenerationAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TryEnqueuePdfGenerationAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                }.Add("PdfVersionType", versionType));
            return warning;
        }
    }

    private async Task<string?> TryEnqueueTicketPrintAsync(
        WeighTransaction entity,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        int? requestedByUserId,
        string warning,
        CancellationToken cancellationToken)
    {
        try
        {
            TraceTicketPrintEvent(
                "Ticket print enqueue requested",
                entity,
                layout,
                source,
                ("RequestedByUserId", requestedByUserId));

            var result = await _outputJobService.EnqueueTicketPrintAsync(
                entity,
                layout,
                source,
                requestedByUserId,
                cancellationToken);

            TraceTicketPrintEvent(
                result.IsSuccess ? "Ticket print enqueue succeeded" : "Ticket print enqueue failed",
                entity,
                layout,
                source,
                ("RequestedByUserId", requestedByUserId),
                ("Error", result.Error));

            return result.IsSuccess ? null : warning;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Print.Failed",
                nameof(TryEnqueueTicketPrintAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TryEnqueueTicketPrintAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                }.Add("TicketLayout", layout).Add("JobSource", source));
            return warning;
        }
    }

    private static void TraceTicketPrintDecision(
        string methodName,
        WeighTransaction entity,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        bool willEnqueue,
        params (string Key, object? Value)[] details)
    {
        TraceTicketPrintEvent(
            $"Ticket print decision in {methodName}: {(willEnqueue ? "enqueue" : "skip")}",
            entity,
            layout,
            source,
            details);
    }

    private static void TraceTicketPrintEvent(
        string message,
        WeighTransaction entity,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        params (string Key, object? Value)[] details)
    {
        var detailText = string.Join(
            ", ",
            details.Select(x => $"{x.Key}={x.Value ?? "<null>"}"));

        global::System.Diagnostics.Trace.TraceInformation(
            "TruckMate.Printing | {0} | Transaction={1}, Vehicle={2}, Layout={3}, Source={4}{5}",
            message,
            entity.TransactionNumber,
            entity.VehicleNumber,
            layout,
            source,
            string.IsNullOrWhiteSpace(detailText) ? string.Empty : ", " + detailText);
    }

    private async Task<string?> TrySaveFinalWeightPdfAsync(
        WeighTransaction entity,
        CompanyProfile companyProfile,
        IReadOnlyCollection<string> snapshotPaths,
        CancellationToken cancellationToken)
    {
        try
        {
            var pdfBytes = await _pdfGenerator.GenerateFinalWeightPdfAsync(
                new FinalWeightPdfModel
                {
                    CompanyProfile = companyProfile.ToDto(),
                    Transaction = entity.ToDto(),
                    SnapshotPaths = snapshotPaths
                },
                cancellationToken);

            var now = _dateTimeProvider.Now;
            var pdfPath = _filePathProvider.BuildPdfPath(entity.TransactionNumber, PdfVersionType.FinalTicket, now);
            await _fileStorage.SaveFileAsync(pdfPath, pdfBytes, cancellationToken);
            entity.AddPdfLog(new PdfLog(pdfPath, PdfVersionType.FinalTicket, now));
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                "Final ticket PDF save failed",
                nameof(TrySaveFinalWeightPdfAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TrySaveFinalWeightPdfAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                });
            return "Transaction was saved, but final PDF auto-save failed.";
        }
    }

    private async Task<string?> TryPrintTicketAsync(
        WeighTransaction entity,
        CompanyProfile companyProfile,
        TicketPrintLayout layout,
        string errorTitle,
        CancellationToken cancellationToken,
        bool markFirstWeightPrinted = false)
    {
        try
        {
            var request = await BuildPrintRequestAsync(entity, companyProfile, layout, cancellationToken);
            await _printService.PrintTicketAsync(request, cancellationToken);

            if (markFirstWeightPrinted)
            {
                entity.MarkFirstWeightPrinted();
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return null;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChanges();
            await LogExceptionAsync(
                ex,
                errorTitle,
                nameof(TryPrintTicketAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(TryPrintTicketAsync),
                    TransactionNumber = entity.TransactionNumber,
                    VehicleNumber = entity.VehicleNumber
                }.Add("TicketLayout", layout));
            return layout == TicketPrintLayout.SplitFirstPass
                ? "First weight was saved, but printing failed."
                : "Transaction was saved, but printing failed.";
        }
    }

    //private async Task<TicketPrintRequest> BuildPrintRequestAsync(
    //    WeighTransaction entity,
    //    CompanyProfile company,
    //    TicketPrintLayout layout,
    //    CancellationToken cancellationToken)
    //{
    //    var dto = entity.ToDto();
    //    var printerSetting = await _printerSettingRepository.GetAsync(cancellationToken);
    //    var supplier = await _supplierRepository.GetByIdAsync(entity.SupplierId, cancellationToken);
    //    var material = await _materialRepository.GetByIdAsync(entity.MaterialId, cancellationToken);
    //    var transporter = entity.TransporterId.HasValue
    //        ? await _transporterRepository.GetByIdAsync(entity.TransporterId.Value, cancellationToken)
    //        : null;

    //    return new TicketPrintRequest
    //    {
    //        Layout = layout,
    //        DocumentName = entity.TransactionNumber,
    //        PreferredPrinterName = printerSetting?.PrinterName,

    //        CompanyName = company.Name,
    //        CompanyAddress = company.Address,
    //        CompanyContact = company.Contact,

    //        TransactionNumber = entity.TransactionNumber,
    //        DirectionText = dto.DirectionType.ToString(),

    //        Supplier = supplier?.Name ?? dto.SupplierId.ToString(),
    //        VehicleNumber = dto.VehicleNumber,
    //        Material = material?.Name ?? dto.MaterialId.ToString(),
    //        Transporter = transporter?.Name ?? dto.TransporterId?.ToString() ?? "",
    //        Driver = dto.DriverName ?? "",

    //        DateTimeInText = dto.FirstWeightDateTimeUtc.ToString("dd/MM/yyyy HH:mm"),
    //        DateTimeOutText = dto.SecondWeightDateTimeUtc?.ToString("dd/MM/yyyy HH:mm") ?? "",

    //        FirstWeightText = dto.FirstWeight.ToString("N0"),
    //        SecondWeightText = dto.SecondWeight?.ToString("N0") ?? "",
    //        NetWeightText = dto.NetWeight?.ToString("N0") ?? "",

    //        Remark = string.Join(", ", dto.Remarks.Select(r => r.Text)),

    //        CopyTag = "Original"
    //    };
    //}

    private async Task<TicketPrintRequest> BuildPrintRequestAsync(
    WeighTransaction entity,
    CompanyProfile company,
    TicketPrintLayout layout,
    CancellationToken cancellationToken)
    {
        var dto = entity.ToDto();
        var printerSetting = await _printerSettingRepository.GetAsync(cancellationToken);
        var supplier = await _supplierRepository.GetByIdAsync(entity.SupplierId, cancellationToken);
        var material = await _materialRepository.GetByIdAsync(entity.MaterialId, cancellationToken);
        var transporter = entity.TransporterId.HasValue
            ? await _transporterRepository.GetByIdAsync(entity.TransporterId.Value, cancellationToken)
            : null;

        var operatorUser = entity.OperatorId > 0
            ? await _userRepository.GetByIdAsync(entity.OperatorId, cancellationToken)
            : null;

        var copyTag = layout == TicketPrintLayout.SplitFirstPass ? "Original" : string.Empty;

        return TicketPrintRequestFactory.Create(
            dto,
            layout,
            new TicketPrintContext(
                company.Name,
                company.Address,
                company.Contact,
                printerSetting?.PrinterName,
                entity.SupplierNameSnapshot ?? supplier?.Name ?? dto.SupplierId.ToString(),
                entity.MaterialNameSnapshot ?? material?.Name ?? dto.MaterialId.ToString(),
                transporter?.Name ?? dto.TransporterId?.ToString() ?? string.Empty,
                operatorUser?.Username ?? string.Empty,
                copyTag));
    }

    public async Task<IReadOnlyList<LookupItemDto>> GetActiveSuppliersAsync(
    CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is not null)
        {
            await _masterDataCache.EnsureSuppliersLoadedAsync(cancellationToken);
            return _masterDataCache.GetSuppliers(includeInactive: false)
                .OrderBy(x => x.Name)
                .Select(x => new LookupItemDto(x.Id, x.Name))
                .ToArray();
        }

        var items = await _supplierRepository.GetActiveAsync(cancellationToken);

        return items
            .OrderBy(x => x.Name)
            .Select(x => new LookupItemDto(x.Id, x.Name))
            .ToList();
    }

    public async Task<IReadOnlyList<LookupItemDto>> GetActiveMaterialsAsync(
        CancellationToken cancellationToken = default)
    {
        if (_masterDataCache is not null)
        {
            await _masterDataCache.EnsureMaterialsLoadedAsync(cancellationToken);
            return _masterDataCache.GetMaterials(includeInactive: false)
                .OrderBy(x => x.Name)
                .Select(x => new LookupItemDto(x.Id, x.Name))
                .ToArray();
        }

        var items = await _materialRepository.GetActiveAsync(cancellationToken);

        return items
            .OrderBy(x => x.Name)
            .Select(x => new LookupItemDto(x.Id, x.Name))
            .ToList();
    }

    public async Task<IReadOnlyList<LookupItemDto>> GetActiveTransportersAsync(
        CancellationToken cancellationToken = default)
    {
        var items = await _transporterRepository.GetActiveAsync(cancellationToken);

        return items
            .OrderBy(x => x.Name)
            .Select(x => new LookupItemDto(x.Id, x.Name))
            .ToList();
    }

    public async Task<IReadOnlyList<CameraLookupDto>> GetActiveCamerasAsync(
        CancellationToken cancellationToken = default)
    {
        var items = await _cameraSettingRepository.GetActiveAsync(cancellationToken);

        return items
            .OrderBy(x => x.Id)
            .Select(x => new CameraLookupDto(x.Id, $"Camera {x.Id}"))
            .ToList();
    }

    public async Task<IReadOnlyList<PendingTransactionListItemDto>> GetPendingTransactionsAsync(
    CancellationToken cancellationToken = default)
    {
        var items = await _transactionRepository.SearchAsync(null, TransactionStatus.Pending, cancellationToken);

        // Local state ("Pending Second Weight") and ERP delivery state ("ERP Sync Pending", ...) are two separate columns.
        var syncStates = await GetErpSyncStatesSafeAsync(items.Where(x => x.HasGatePass).Select(x => x.Id).ToArray(), cancellationToken);

        return items
            .OrderByDescending(x => x.FirstWeightDateTimeUtc)
            .Select(x => new PendingTransactionListItemDto
            {
                Id = x.Id,
                TransactionNumber = x.TransactionNumber,
                VehicleNumber = x.VehicleNumber,
                PurchaseOrderNumber = x.PurchaseOrderNumber,
                BagCount = x.BagCount,
                FirstWeight = x.FirstWeight,
                FirstWeightDateTimeUtc = x.FirstWeightDateTimeUtc,
                GatePassNumber = x.GatePassNumber,
                ErpFlow = x.ErpFlow,
                ErpRecordNumber = x.ErpRecordNumber,
                ErpSyncState = x.HasGatePass
                    ? syncStates.TryGetValue(x.Id, out var syncState) ? syncState : ErpSyncStateText.Pending
                    : ErpSyncStateText.NotApplicable,

                FirstWeightRemark = x.Remarks
                    .Where(r => r.IsInitial)
                    .OrderByDescending(r => r.CreatedAtUtc)
                    .Select(r => r.Text)
                    .FirstOrDefault()
            })
            .ToList();
    }

    /// <summary>Whether ERP Gate Pass verification is on (the operator screens show it plainly).</summary>
    public async Task<GatePassModeInfo> GetGatePassModeAsync(CancellationToken cancellationToken = default)
    {
        if (_gatePassSyncService is null)
            return new GatePassModeInfo();

        try
        {
            return await _gatePassSyncService.GetModeAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await LogExceptionAsync(ex, "Gate Pass mode could not be read", nameof(GetGatePassModeAsync), cancellationToken);
            return new GatePassModeInfo { IsEnabled = true, IsConfigured = false, ConfigurationProblem = "The ERP settings could not be read." };
        }
    }

    private async Task<IReadOnlyDictionary<long, string>> GetErpSyncStatesSafeAsync(
        IReadOnlyCollection<long> transactionIds,
        CancellationToken cancellationToken)
    {
        if (_gatePassSyncService is null || transactionIds.Count == 0)
            return new Dictionary<long, string>();

        try
        {
            return await _gatePassSyncService.GetSyncStatesAsync(transactionIds, cancellationToken)
                ?? new Dictionary<long, string>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The pending list must always load; a missing ERP state only shows the neutral "pending" wording.
            await LogExceptionAsync(ex, "ERP sync states could not be read", nameof(GetPendingTransactionsAsync), cancellationToken);
            return new Dictionary<long, string>();
        }
    }

    public Task<IReadOnlyList<DirectionOptionDto>> GetDirectionOptionsAsync(
    CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<DirectionOptionDto>>(
            new List<DirectionOptionDto>
            {
            // IN
            new()
            {
                Id = 1,
                DirectionType = DirectionType.GR,
                DisplayDirection = "IN",
                Name = "Direct import purchasing"
            },
            new()
            {
                Id = 2,
                DirectionType = DirectionType.GR,
                DisplayDirection = "IN",
                Name = "Local Purchasing"
            },
            

            // OUT
            new()
            {
                Id = 3,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Feed Sale"
            },
            new()
            {
                Id = 4,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Material sale (credit)"
            },
            new()
            {
                Id = 5,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Material sale"
            },
            new()
            {
                Id = 6,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Empty Damage Bag sale"
            },
            new()
            {
                Id = 7,
                DirectionType = DirectionType.GD,
                DisplayDirection = "OUT",
                Name = "Miscellaneous sale"
            },

            // INTERNAL TRANSFER
            new()
            {
                Id = 8,
                DirectionType = DirectionType.IT,
                DisplayDirection = DirectionTypeExtensions.InternalTransferText,
                Name = "Internal Transfer"
            },

            });
    }

    public async Task<LookupItemDto> EnsureSupplierAsync(
    string name,
    CancellationToken cancellationToken = default)
    {
        RequireOperationalUserOrThrow();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Supplier name is required.", nameof(name));

        var normalized = name.Trim();

        var existing = await _supplierRepository.GetByNameAsync(normalized, cancellationToken);
        if (existing is not null)
            return new LookupItemDto(existing.Id, existing.Name);

        var entity = new Supplier(
            normalized,
            address: null,
            contact: null);

        await _supplierRepository.AddAsync(entity, cancellationToken);
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsSupplierOrMaterialDuplicateFailure(ex))
        {
            _unitOfWork.ClearChanges();
            existing = await _supplierRepository.GetByNameAsync(normalized, cancellationToken);
            if (existing is not null)
                return new LookupItemDto(existing.Id, existing.Name);

            throw;
        }

        await RefreshSupplierCacheAfterCommitAsync(nameof(EnsureSupplierAsync));

        return new LookupItemDto(entity.Id, entity.Name);
    }

    public async Task<IReadOnlyList<WeighTransactionDto>> SearchReprintTicketsAsync(
    string? ticketNumber,
    string? vehicleNumber,
    TransactionStatus? status,
    int take = 50,
    CancellationToken cancellationToken = default)
    {
        var filter = new TransactionReportFilter
        {
            TransactionNumber = string.IsNullOrWhiteSpace(ticketNumber) ? null : ticketNumber.Trim(),
            VehicleNumber = string.IsNullOrWhiteSpace(vehicleNumber) ? null : vehicleNumber.Trim().ToUpperInvariant(),
            Status = status,
            ReportType = TransactionReportType.AllTransactions
        };

        // Fresh, untracked query with ordering and the row limit applied in SQL: a transaction completed a moment ago
        // is visible without a re-login and the whole history is never loaded to show the newest rows.
        var selectedRows = await _transactionRepository.SearchRecentAsync(
            filter,
            Math.Clamp(take, 1, 500),
            cancellationToken);

        var supplierCache = new Dictionary<int, string>();
        var materialCache = new Dictionary<int, string>();
        var transporterCache = new Dictionary<int, string>();
        var driverCache = new Dictionary<int, string>();
        var userCache = new Dictionary<int, string>();
        var results = new List<WeighTransactionDto>(selectedRows.Count);

        foreach (var entity in selectedRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await BuildDisplayTransactionDtoAsync(
                entity,
                supplierCache,
                materialCache,
                transporterCache,
                driverCache,
                userCache,
                cancellationToken));
        }

        return results;
    }

    private async Task<WeighTransactionDto> BuildDisplayTransactionDtoAsync(
        WeighTransaction entity,
        Dictionary<int, string> supplierCache,
        Dictionary<int, string> materialCache,
        Dictionary<int, string> transporterCache,
        Dictionary<int, string> driverCache,
        Dictionary<int, string> userCache,
        CancellationToken cancellationToken)
    {
        var baseDto = entity.ToDto();

        var supplierName = entity.SupplierNameSnapshot ?? await GetCachedSupplierNameAsync(entity.SupplierId, supplierCache, cancellationToken);
        var materialName = entity.MaterialNameSnapshot ?? await GetCachedMaterialNameAsync(entity.MaterialId, materialCache, cancellationToken);

        var transporterName = entity.TransporterId.HasValue
            ? await GetCachedTransporterNameAsync(entity.TransporterId.Value, transporterCache, cancellationToken)
            : string.Empty;

        var driverName = baseDto.DriverName;
        if (string.IsNullOrWhiteSpace(driverName) && entity.DriverId.HasValue)
            driverName = await GetCachedDriverNameAsync(entity.DriverId.Value, driverCache, cancellationToken);

        var operatorName = await GetCachedOperatorNameAsync(entity.OperatorId, userCache, cancellationToken);

        return new WeighTransactionDto
        {
            Id = baseDto.Id,
            TransactionNumber = baseDto.TransactionNumber,
            VehicleNumber = baseDto.VehicleNumber,
            DirectionType = baseDto.DirectionType,
            Status = baseDto.Status,
            DirectionOptionId = baseDto.DirectionOptionId,
            DirectionOptionName = baseDto.DirectionOptionName,
            SupplierId = baseDto.SupplierId,
            MaterialId = baseDto.MaterialId,
            TransporterId = baseDto.TransporterId,
            SupplierName = supplierName,
            MaterialName = materialName,
            TransporterName = transporterName,
            GatePassNumber = baseDto.GatePassNumber,
            ErpFlow = baseDto.ErpFlow,
            ErpOperationCode = baseDto.ErpOperationCode,
            ErpDocumentKind = baseDto.ErpDocumentKind,
            ErpRecordNumber = baseDto.ErpRecordNumber,
            TransferNumber = baseDto.TransferNumber,
            DriverId = baseDto.DriverId,
            DriverName = driverName,
            JobNo = baseDto.JobNo,
            PurchaseOrderNumber = baseDto.PurchaseOrderNumber,
            BagCount = baseDto.BagCount,
            BagLines = baseDto.BagLines,
            FirstWeight = baseDto.FirstWeight,
            FirstWeightDateTimeUtc = baseDto.FirstWeightDateTimeUtc,
            SecondWeight = baseDto.SecondWeight,
            SecondWeightDateTimeUtc = baseDto.SecondWeightDateTimeUtc,
            NetWeight = baseDto.NetWeight,
            ScaleNetWeightKg = baseDto.ScaleNetWeightKg,
            BagDeductionKg = baseDto.BagDeductionKg,
            FinalNetWeightKg = baseDto.FinalNetWeightKg,
            NetAfterBagDeductionKg = baseDto.NetAfterBagDeductionKg,
            QualityDeductionMode = baseDto.QualityDeductionMode,
            QualityDeductionPercentage = baseDto.QualityDeductionPercentage,
            QualityDeductionQuantityKg = baseDto.QualityDeductionQuantityKg,
            QualityDeductionKg = baseDto.QualityDeductionKg,
            BagCode = baseDto.BagCode,
            BagName = baseDto.BagName,
            BagUnitWeightGrams = baseDto.BagUnitWeightGrams,
            IsFirstWeightPrinted = baseDto.IsFirstWeightPrinted,
            IsManualEntry = baseDto.IsManualEntry,
            OperatorId = baseDto.OperatorId,
            OperatorName = operatorName,
            PrintMode = baseDto.PrintMode,
            PdfLogs = baseDto.PdfLogs,
            Remarks = baseDto.Remarks,
            Snapshots = baseDto.Snapshots
        };
    }

    private async Task<string> GetCachedSupplierNameAsync(
        int supplierId,
        Dictionary<int, string> cache,
        CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(supplierId, out var cached))
            return cached;

        var supplier = await _supplierRepository.GetByIdAsync(supplierId, cancellationToken);
        var name = supplier?.Name ?? string.Empty;
        cache[supplierId] = name;
        return name;
    }

    private async Task<string> GetCachedMaterialNameAsync(
        int materialId,
        Dictionary<int, string> cache,
        CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(materialId, out var cached))
            return cached;

        var material = await _materialRepository.GetByIdAsync(materialId, cancellationToken);
        var name = material?.Name ?? string.Empty;
        cache[materialId] = name;
        return name;
    }

    private async Task<string> GetCachedTransporterNameAsync(
        int transporterId,
        Dictionary<int, string> cache,
        CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(transporterId, out var cached))
            return cached;

        var transporter = await _transporterRepository.GetByIdAsync(transporterId, cancellationToken);
        var name = transporter?.Name ?? string.Empty;
        cache[transporterId] = name;
        return name;
    }

    private async Task<string> GetCachedDriverNameAsync(
        int driverId,
        Dictionary<int, string> cache,
        CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(driverId, out var cached))
            return cached;

        var driver = await _driverRepository.GetByIdAsync(driverId, cancellationToken);
        var name = driver?.Name ?? string.Empty;
        cache[driverId] = name;
        return name;
    }

    private async Task<string> GetCachedOperatorNameAsync(
        int operatorId,
        Dictionary<int, string> cache,
        CancellationToken cancellationToken)
    {
        if (operatorId <= 0)
            return string.Empty;

        if (cache.TryGetValue(operatorId, out var cached))
            return cached;

        var user = await _userRepository.GetByIdAsync(operatorId, cancellationToken);
        var name = user?.Username ?? string.Empty;
        cache[operatorId] = name;
        return name;
    }

    //RE PRINT

    public async Task<Result> ReprintDuplicateFullTicketAsync(
        string transactionNumber,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(transactionNumber))
                return Result.Failure("Transaction number is required.");

            var currentUser = _userContext.GetCurrentUser();
            if (!currentUser.IsAuthenticated)
                return Result.Failure("User is not authenticated.");

            if (!AccessPolicy.IsOperationalUser(currentUser))
                return Result.Failure(AccessPolicy.OperationalUserMessage);

            // Reload the completed transaction from the database for this operation (a tracked copy from earlier in the
            // session may still say Pending).
            _unitOfWork.ClearChanges();
            var entity = await _transactionRepository.GetByTransactionNumberAsync(
                transactionNumber.Trim(),
                cancellationToken);

            if (entity is null)
                return Result.Failure("Transaction not found.");

            var companyProfile = await _companyProfileRepository.GetAsync(cancellationToken);
            if (companyProfile is null)
                return Result.Failure("Company profile is not configured.");

            if (entity.Status != TransactionStatus.Completed)
                return Result.Failure("Only completed transactions can print a full duplicate ticket.");

            if (entity.PrintMode == TicketPrintMode.None)
                return Result.Failure("Printing is disabled for this transaction.");

            var enqueue = await _outputJobService.EnqueueTicketPrintAsync(
                entity,
                TicketPrintLayout.FullFinal,
                TicketPrintJobSource.ReprintFinalTicket,
                currentUser.UserId,
                cancellationToken);

            return enqueue.IsSuccess
                ? Result.Success()
                : Result.Failure(enqueue.Error ?? "Duplicate full ticket could not be queued.");
        }
        catch (Exception ex)
        {
            await LogExceptionAsync(
                ex,
                "Duplicate full ticket reprint failed",
                nameof(ReprintDuplicateFullTicketAsync),
                cancellationToken,
                new ExceptionLogContext
                {
                    MethodName = nameof(ReprintDuplicateFullTicketAsync),
                    TransactionNumber = transactionNumber
                });

            return Result.Failure("Duplicate ticket could not be printed. The error was logged for Super Admin review.");
        }
    }
    

    public async Task<LookupItemDto> EnsureMaterialAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        RequireOperationalUserOrThrow();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Material name is required.", nameof(name));

        var normalized = name.Trim();

        var existing = await _materialRepository.GetByNameAsync(normalized, cancellationToken);
        if (existing is not null)
            return new LookupItemDto(existing.Id, existing.Name);

        var entity = new Material(
            normalized,
            Material.LocalDefaultMaterialType);

        await _materialRepository.AddAsync(entity, cancellationToken);
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsSupplierOrMaterialDuplicateFailure(ex))
        {
            _unitOfWork.ClearChanges();
            existing = await _materialRepository.GetByNameAsync(normalized, cancellationToken);
            if (existing is not null)
                return new LookupItemDto(existing.Id, existing.Name);

            throw;
        }

        await RefreshMaterialCacheAfterCommitAsync(nameof(EnsureMaterialAsync));

        return new LookupItemDto(entity.Id, entity.Name);
    }

    //public async Task<string> GenerateTransactionNumberAsync(
    //CancellationToken cancellationToken = default)
    //{
    //    var year = DateTime.Now.Year;
    //    var shortYear = year % 100;

    //    var lastNumber = await _transactionRepository
    //        .GetLastTransactionNumberForYearAsync(year, cancellationToken);

    //    var nextSequence = 1;

    //    if (!string.IsNullOrWhiteSpace(lastNumber))
    //    {
    //        var parts = lastNumber.Split('-');

    //        if (parts.Length == 2 && int.TryParse(parts[1], out var lastSequence))
    //        {
    //            nextSequence = lastSequence + 1;
    //        }
    //    }

    //    return $"{shortYear:D2}-{nextSequence:D5}";
    //}

    public Task<string> GenerateTransactionNumberAsync(
    CancellationToken cancellationToken = default)
    {
        RequireOperationalUserOrThrow();
        return _transactionNumberAllocator.AllocateAsync(cancellationToken);
    }

    /// <summary>Guard for the public helpers that write (master data, transaction numbers) outside the guarded commands.</summary>
    private void RequireOperationalUserOrThrow()
    {
        var access = AccessPolicy.RequireOperationalUser(_userContext);
        if (!access.IsSuccess)
            throw new UnauthorizedAccessException(access.Error);
    }


    public async Task<LookupItemDto> EnsureTransporterAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        RequireOperationalUserOrThrow();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Transporter name is required.", nameof(name));

        var trimmedName = name.Trim();
        var normalizedName = trimmedName.ToUpperInvariant();
        var existing = await _transporterRepository.GetByNormalizedNameAsync(normalizedName, cancellationToken);

        if (existing is not null)
            return new LookupItemDto(existing.Id, existing.Name);

        var entity = new Transporter(trimmedName);

        await _transporterRepository.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new LookupItemDto(entity.Id, entity.Name);
    }
}

public sealed class CheckVehicleEntryStateResponse
{
    public string VehicleNumber { get; init; } = string.Empty;
    public bool IsDeckEmpty { get; init; }
    public decimal CurrentWeight { get; init; }
    public bool HasPendingTransaction { get; init; }
    public long? PendingTransactionId { get; init; }
    public string? PendingTransactionNumber { get; init; }

    /// <summary>Every open (Pending Second Weight) transaction of this vehicle. More than one means the operator must choose.</summary>
    public IReadOnlyList<PendingTransactionListItemDto> PendingTransactions { get; init; } = Array.Empty<PendingTransactionListItemDto>();

    public bool HasSeveralPendingTransactions => PendingTransactions.Count > 1;
}
