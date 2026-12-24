using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Reports;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Mappings;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Reports.Services;

public sealed class ReportsService
{
    private readonly IWeighTransactionRepository _transactionRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IMaterialRepository _materialRepository;
    private readonly ITransporterRepository _transporterRepository;
    private readonly IDriverRepository _driverRepository;
    private readonly IUserRepository _userRepository;

    public ReportsService(
        IWeighTransactionRepository transactionRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        ITransporterRepository transporterRepository,
        IDriverRepository driverRepository,
        IUserRepository userRepository)
    {
        _transactionRepository = transactionRepository ?? throw new ArgumentNullException(nameof(transactionRepository));
        _supplierRepository = supplierRepository ?? throw new ArgumentNullException(nameof(supplierRepository));
        _materialRepository = materialRepository ?? throw new ArgumentNullException(nameof(materialRepository));
        _transporterRepository = transporterRepository ?? throw new ArgumentNullException(nameof(transporterRepository));
        _driverRepository = driverRepository ?? throw new ArgumentNullException(nameof(driverRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
    }

    public async Task<TransactionReportResultDto> GetTransactionReportAsync(
        TransactionReportFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var normalizedFilter = NormalizeDimoJobNoFilter(filter);

        var rows = await _transactionRepository.SearchReportAsync(normalizedFilter, cancellationToken);

        var supplierCache = new Dictionary<int, string>();
        var materialCache = new Dictionary<int, string>();
        var transporterCache = new Dictionary<int, string>();
        var driverCache = new Dictionary<int, string>();
        var userCache = new Dictionary<int, string>();

        var items = new List<WeighTransactionDto>();

        foreach (var entity in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var baseDto = entity.ToDto();

            var supplierName = entity.SupplierNameSnapshot ?? await GetSupplierNameAsync(entity.SupplierId, supplierCache, cancellationToken);
            var materialName = entity.MaterialNameSnapshot ?? await GetMaterialNameAsync(entity.MaterialId, materialCache, cancellationToken);

            string? transporterName = null;
            if (entity.TransporterId.HasValue)
            {
                transporterName = await GetTransporterNameAsync(
                    entity.TransporterId.Value,
                    transporterCache,
                    cancellationToken);
            }

            var driverName = baseDto.DriverName;
            if (string.IsNullOrWhiteSpace(driverName) && entity.DriverId.HasValue)
            {
                driverName = await GetDriverNameAsync(
                    entity.DriverId.Value,
                    driverCache,
                    cancellationToken);
            }

            var operatorName = await GetOperatorNameAsync(entity.OperatorId, userCache, cancellationToken);

            items.Add(new WeighTransactionDto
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
                Remarks = baseDto.Remarks,
                Snapshots = baseDto.Snapshots,
                PdfLogs = baseDto.PdfLogs
            });
        }

        return new TransactionReportResultDto
        {
            TotalRecords = items.Count,
            PendingCount = items.Count(x => x.Status == TransactionStatus.Pending),
            CompletedCount = items.Count(x => x.Status == TransactionStatus.Completed),
            CancelledCount = items.Count(x => x.Status == TransactionStatus.Cancelled),
            TotalNetWeight = items.Sum(x => x.NetWeight ?? 0),
            TotalScaleNetWeight = items.Sum(x => x.ScaleNetWeightDisplay),
            TotalBagDeduction = items.Sum(x => x.BagDeductionDisplay),
            TotalFinalNetWeight = items.Sum(x => x.FinalNetWeightDisplay),
            Items = items
        };
    }

    //private static void NormalizeDimoJobNoFilter(TransactionReportFilter filter)
    //{
    //    if (string.IsNullOrWhiteSpace(filter.JobNo))
    //        return;

    //    filter.JobNo = DimoJobNumberHelper.NormalizeFilter(filter.JobNo);
    //}


    private static TransactionReportFilter NormalizeDimoJobNoFilter(TransactionReportFilter filter)
    {
        if (string.IsNullOrWhiteSpace(filter.JobNo))
            return filter;

        return new TransactionReportFilter
        {
            FromDateUtc = filter.FromDateUtc,
            ToDateUtc = filter.ToDateUtc,
            TransactionNumber = filter.TransactionNumber,
            VehicleNumber = filter.VehicleNumber,
            JobNo = DimoJobNumberHelper.NormalizeFilter(filter.JobNo),
            Status = filter.Status,
            SupplierId = filter.SupplierId,
            MaterialId = filter.MaterialId,
            TransporterId = filter.TransporterId,
            OperatorId = filter.OperatorId,
            DirectionType = filter.DirectionType,
            DirectionOptionId = filter.DirectionOptionId,
            ReportType = filter.ReportType
        };
    }

    private async Task<string> GetSupplierNameAsync(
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

    private async Task<string> GetMaterialNameAsync(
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

    private async Task<string> GetTransporterNameAsync(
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

    private async Task<string> GetDriverNameAsync(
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

    private async Task<string> GetOperatorNameAsync(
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
}



//using TruckMate.Application.Abstractions.Persistence;
//using TruckMate.Application.DTOs.Reports;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Mappings;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Application.Features.Reports.Services;

//public sealed class ReportsService
//{
//    private readonly IWeighTransactionRepository _transactionRepository;
//    private readonly ISupplierRepository _supplierRepository;
//    private readonly IMaterialRepository _materialRepository;
//    private readonly ITransporterRepository _transporterRepository;

//    public ReportsService(
//        IWeighTransactionRepository transactionRepository,
//        ISupplierRepository supplierRepository,
//        IMaterialRepository materialRepository,
//        ITransporterRepository transporterRepository)
//    {
//        _transactionRepository = transactionRepository ?? throw new ArgumentNullException(nameof(transactionRepository));
//        _supplierRepository = supplierRepository ?? throw new ArgumentNullException(nameof(supplierRepository));
//        _materialRepository = materialRepository ?? throw new ArgumentNullException(nameof(materialRepository));
//        _transporterRepository = transporterRepository ?? throw new ArgumentNullException(nameof(transporterRepository));
//    }

//    public async Task<TransactionReportResultDto> GetTransactionReportAsync(
//        TransactionReportFilter filter,
//        CancellationToken cancellationToken = default)
//    {
//        var rows = await _transactionRepository.SearchReportAsync(filter, cancellationToken);

//        var supplierNameCache = new Dictionary<int, string>();
//        var materialNameCache = new Dictionary<int, string>();
//        var transporterNameCache = new Dictionary<int, string>();

//        var items = new List<WeighTransactionDto>();

//        foreach (var entity in rows)
//        {
//            cancellationToken.ThrowIfCancellationRequested();

//            var baseDto = entity.ToDto();

//            var supplierName = await GetSupplierNameAsync(
//                entity.SupplierId,
//                supplierNameCache,
//                cancellationToken);

//            var materialName = await GetMaterialNameAsync(
//                entity.MaterialId,
//                materialNameCache,
//                cancellationToken);

//            var transporterName = entity.TransporterId.HasValue
//                ? await GetTransporterNameAsync(
//                    entity.TransporterId.Value,
//                    transporterNameCache,
//                    cancellationToken)
//                : null;

//            items.Add(new WeighTransactionDto
//            {
//                Id = baseDto.Id,
//                TransactionNumber = baseDto.TransactionNumber,
//                VehicleNumber = baseDto.VehicleNumber,
//                DirectionType = baseDto.DirectionType,
//                Status = baseDto.Status,

//                DirectionOptionId = baseDto.DirectionOptionId,
//                DirectionOptionName = baseDto.DirectionOptionName,

//                SupplierId = baseDto.SupplierId,
//                MaterialId = baseDto.MaterialId,
//                TransporterId = baseDto.TransporterId,

//                SupplierName = supplierName,
//                MaterialName = materialName,
//                TransporterName = transporterName,

//                DriverId = baseDto.DriverId,
//                DriverName = baseDto.DriverName,

//                FirstWeight = baseDto.FirstWeight,
//                FirstWeightDateTimeUtc = baseDto.FirstWeightDateTimeUtc,
//                SecondWeight = baseDto.SecondWeight,
//                SecondWeightDateTimeUtc = baseDto.SecondWeightDateTimeUtc,
//                NetWeight = baseDto.NetWeight,

//                IsFirstWeightPrinted = baseDto.IsFirstWeightPrinted,
//                IsManualEntry = baseDto.IsManualEntry,
//                OperatorId = baseDto.OperatorId,

//                PrintMode = baseDto.PrintMode,

//                PdfLogs = baseDto.PdfLogs,
//                Remarks = baseDto.Remarks,
//                Snapshots = baseDto.Snapshots
//            });
//        }

//        return new TransactionReportResultDto
//        {
//            TotalRecords = items.Count,
//            PendingCount = items.Count(x => x.Status == TransactionStatus.Pending),
//            CompletedCount = items.Count(x => x.Status == TransactionStatus.Completed),
//            CancelledCount = items.Count(x => x.Status == TransactionStatus.Cancelled),
//            TotalNetWeight = items.Sum(x => x.NetWeight ?? 0),
//            Items = items
//        };
//    }

//    private async Task<string> GetSupplierNameAsync(
//        int supplierId,
//        Dictionary<int, string> cache,
//        CancellationToken cancellationToken)
//    {
//        if (cache.TryGetValue(supplierId, out var cachedName))
//            return cachedName;

//        var supplier = await _supplierRepository.GetByIdAsync(supplierId, cancellationToken);
//        var name = supplier?.Name ?? supplierId.ToString();

//        cache[supplierId] = name;
//        return name;
//    }

//    private async Task<string> GetMaterialNameAsync(
//        int materialId,
//        Dictionary<int, string> cache,
//        CancellationToken cancellationToken)
//    {
//        if (cache.TryGetValue(materialId, out var cachedName))
//            return cachedName;

//        var material = await _materialRepository.GetByIdAsync(materialId, cancellationToken);
//        var name = material?.Name ?? materialId.ToString();

//        cache[materialId] = name;
//        return name;
//    }

//    private async Task<string?> GetTransporterNameAsync(
//        int transporterId,
//        Dictionary<int, string> cache,
//        CancellationToken cancellationToken)
//    {
//        if (cache.TryGetValue(transporterId, out var cachedName))
//            return cachedName;

//        var transporter = await _transporterRepository.GetByIdAsync(transporterId, cancellationToken);
//        var name = transporter?.Name ?? transporterId.ToString();

//        cache[transporterId] = name;
//        return name;
//    }
//}



//using TruckMate.Application.Abstractions.Persistence;
//using TruckMate.Application.DTOs.Reports;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Mappings;
//using TruckMate.Domain.Enums;

//namespace TruckMate.Application.Features.Reports.Services;

//public sealed class ReportsService
//{
//    private readonly IWeighTransactionRepository _transactionRepository;

//    public ReportsService(IWeighTransactionRepository transactionRepository)
//    {
//        _transactionRepository = transactionRepository;
//    }

//    public async Task<TransactionReportResultDto> GetTransactionReportAsync(
//        TransactionReportFilter filter,
//        CancellationToken cancellationToken = default)
//    {
//        var rows = await _transactionRepository.SearchReportAsync(filter, cancellationToken);

//        var items = rows
//            .Select(x => x.ToDto())
//            .ToList();

//        return new TransactionReportResultDto
//        {
//            TotalRecords = items.Count,
//            PendingCount = items.Count(x => x.Status == TransactionStatus.Pending),
//            CompletedCount = items.Count(x => x.Status == TransactionStatus.Completed),
//            CancelledCount = items.Count(x => x.Status == TransactionStatus.Cancelled),
//            TotalNetWeight = items.Sum(x => x.NetWeight ?? 0),
//            Items = items
//        };
//    }
//}
