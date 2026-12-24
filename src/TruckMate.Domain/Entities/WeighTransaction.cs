using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;
using TruckMate.Domain.ValueObjects;

namespace TruckMate.Domain.Entities;

public sealed class WeighTransaction : AuditableEntity<long>
{
    private readonly List<TransactionRemark> _remarks = new();
    private readonly List<WeightSnapshot> _snapshots = new();
    private readonly List<PdfLog> _pdfLogs = new();
    private readonly List<WeighTransactionBagLine> _bagLines = new();

    public int? DirectionOptionId { get; private set; }
    public string? DirectionOptionName { get; private set; }

    public string TransactionNumber { get; private set; } = string.Empty;
    public string VehicleNumber { get; private set; } = string.Empty;

    public string? JobNo { get; private set; }
    public string? PurchaseOrderNumber { get; private set; }
    public int? BagCount { get; private set; }

    public DirectionType DirectionType { get; private set; }
    public TransactionStatus Status { get; private set; }

    public int SupplierId { get; private set; }
    public int MaterialId { get; private set; }

    public int? TransporterId { get; private set; }
    public int? DriverId { get; private set; }

    public string? DriverName { get; private set; }

    public decimal FirstWeight { get; private set; }
    public DateTime FirstWeightDateTimeUtc { get; private set; }

    public decimal? SecondWeight { get; private set; }
    public DateTime? SecondWeightDateTimeUtc { get; private set; }

    public decimal? NetWeight { get; private set; }

    // ERP Gate Pass association (all null for transactions weighed without the ERP Gate Pass integration).
    public string? GatePassNumber { get; private set; }
    public string? ErpFlow { get; private set; }
    public string? ErpOperationCode { get; private set; }
    /// <summary>"Collection" or "Dispatch": which ERP endpoint family this transaction's weights go to.</summary>
    public string? ErpDocumentKind { get; private set; }
    /// <summary>ERP weighing record (weight_record_no / weighbridge_no). Set once; the tare always goes to this same record.</summary>
    public string? ErpRecordNumber { get; private set; }
    public string? TransferNumber { get; private set; }

    // Ticket/reprint snapshots so a ticket never depends on the ERP or on later master-data renames.
    public string? SupplierNameSnapshot { get; private set; }
    public string? MaterialNameSnapshot { get; private set; }

    public bool IsFirstWeightPrinted { get; private set; }
    public bool IsManualEntry { get; private set; }

    public int OperatorId { get; private set; }

    public TicketPrintMode PrintMode { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
    public WeighTransactionBagDetail? BagDetail { get; private set; }
    public IReadOnlyCollection<WeighTransactionBagLine> BagLines => _bagLines.AsReadOnly();

    public IReadOnlyCollection<TransactionRemark> Remarks => _remarks.AsReadOnly();
    public IReadOnlyCollection<WeightSnapshot> Snapshots => _snapshots.AsReadOnly();
    public IReadOnlyCollection<PdfLog> PdfLogs => _pdfLogs.AsReadOnly();

    private WeighTransaction() { }

    private WeighTransaction(
        string transactionNumber,
        string vehicleNumber,
        DirectionType directionType,
        int supplierId,
        int materialId,
        int? transporterId,
        int? driverId,
        string? driverName,
        decimal firstWeight,
        bool isManualEntry,
        int operatorId,
        string? remarks,
        TicketPrintMode printMode,
        DateTime? weighedAt = null,
        string? jobNo = null,
        string? purchaseOrderNumber = null,
        int? bagCount = null)
    {
        TransactionNumber = ValidateRequired(transactionNumber, nameof(transactionNumber));
        VehicleNumber = VehicleNumberValue(vehicleNumber);
        JobNo = NormalizeOptional(jobNo);
        PurchaseOrderNumber = NormalizePurchaseOrderNumber(purchaseOrderNumber);
        BagCount = ValidateBagCount(bagCount);
        DirectionType = directionType;

        if (supplierId <= 0)
            throw new ArgumentOutOfRangeException(nameof(supplierId));

        if (materialId <= 0)
            throw new ArgumentOutOfRangeException(nameof(materialId));

        if (transporterId.HasValue && transporterId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(transporterId));

        if (driverId.HasValue && driverId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(driverId));

        if (firstWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(firstWeight), "First weight cannot be negative.");

        if (operatorId <= 0)
            throw new ArgumentOutOfRangeException(nameof(operatorId));

        SupplierId = supplierId;
        MaterialId = materialId;
        TransporterId = transporterId;
        DriverId = driverId;
        DriverName = NormalizeOptional(driverName);

        FirstWeight = RoundWeight(firstWeight);
        var now = weighedAt ?? DateTime.Now;
        FirstWeightDateTimeUtc = now;

        IsManualEntry = isManualEntry;
        OperatorId = operatorId;
        Status = TransactionStatus.Pending;
        IsFirstWeightPrinted = false;
        PrintMode = printMode;

        if (!string.IsNullOrWhiteSpace(remarks))
        {
            _remarks.Add(TransactionRemark.CreateInitial(remarks, now));
        }

    }

    public static WeighTransaction CreateFirstWeight(
        string transactionNumber,
        string vehicleNumber,
        DirectionType directionType,
        int supplierId,
        int materialId,
        int? transporterId,
        int? driverId,
        string? driverName,
        decimal firstWeight,
        bool isManualEntry,
        int operatorId,
        string? remarks,
        TicketPrintMode printMode,
        DateTime? weighedAt = null,
        string? jobNo = null,
        string? purchaseOrderNumber = null,
        int? bagCount = null)
    {
        return new WeighTransaction(
            transactionNumber,
            vehicleNumber,
            directionType,
            supplierId,
            materialId,
            transporterId,
            driverId,
            driverName,
            firstWeight,
            isManualEntry,
            operatorId,
            remarks,
            printMode,
            weighedAt,
            jobNo,
            purchaseOrderNumber,
            bagCount);
    }

    public void CompleteSecondWeight(decimal secondWeight, int operatorId, string? appendRemarks, DateTime? weighedAt = null)
    {
        if (Status != TransactionStatus.Pending)
            throw new InvalidOperationException("Only pending transactions can be completed.");

        if (secondWeight < 0)
            throw new ArgumentOutOfRangeException(nameof(secondWeight), "Second weight cannot be negative.");

        if (operatorId <= 0)
            throw new ArgumentOutOfRangeException(nameof(operatorId));

        SecondWeight = RoundWeight(secondWeight);
        var now = weighedAt ?? DateTime.Now;
        SecondWeightDateTimeUtc = now;
        OperatorId = operatorId;

        NetWeight = CalculateNetWeight();
        Status = TransactionStatus.Completed;

        if (!string.IsNullOrWhiteSpace(appendRemarks))
        {
            _remarks.Add(TransactionRemark.CreateAppend(appendRemarks, now));
        }
    }

    /// <summary>Attaches the verified ERP Gate Pass. Only a pending transaction, and only once.</summary>
    public void AttachGatePass(
        string gatePassNumber,
        string erpDocumentKind,
        string? erpFlow,
        string? erpOperationCode,
        string? erpRecordNumber,
        string? transferNumber)
    {
        if (Status != TransactionStatus.Pending)
            throw new InvalidOperationException("A Gate Pass can only be attached to a pending transaction.");
        if (!string.IsNullOrWhiteSpace(GatePassNumber))
            throw new InvalidOperationException("This transaction already has a Gate Pass.");

        GatePassNumber = ValidateRequired(gatePassNumber, nameof(gatePassNumber));
        ErpDocumentKind = ValidateRequired(erpDocumentKind, nameof(erpDocumentKind));
        ErpFlow = NormalizeOptional(erpFlow);
        ErpOperationCode = NormalizeOptional(erpOperationCode);
        ErpRecordNumber = NormalizeOptional(erpRecordNumber);
        TransferNumber = NormalizeOptional(transferNumber);
    }

    /// <summary>Stores the ERP record reference. Idempotent for the same value; a different value is never accepted.</summary>
    public void SetErpRecordNumber(string erpRecordNumber)
    {
        var value = ValidateRequired(erpRecordNumber, nameof(erpRecordNumber));
        if (string.IsNullOrWhiteSpace(GatePassNumber))
            throw new InvalidOperationException("This transaction has no Gate Pass.");
        if (!string.IsNullOrWhiteSpace(ErpRecordNumber) &&
            !string.Equals(ErpRecordNumber, value, StringComparison.Ordinal))
            throw new InvalidOperationException("This transaction is already linked to a different ERP record.");

        ErpRecordNumber = value;
    }

    public void SetPartySnapshots(string? supplierName, string? materialName)
    {
        SupplierNameSnapshot = NormalizeOptional(supplierName);
        MaterialNameSnapshot = NormalizeOptional(materialName);
    }

    public bool HasGatePass => !string.IsNullOrWhiteSpace(GatePassNumber);

    public void MarkFirstWeightPrinted()
    {
        if (Status == TransactionStatus.Cancelled)
            throw new InvalidOperationException("Cancelled transaction cannot be printed.");

        IsFirstWeightPrinted = true;
    }

    public void Cancel(string reason)
    {
        if (Status == TransactionStatus.Completed)
            throw new InvalidOperationException("Completed transaction cannot be cancelled.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Cancellation reason is required.", nameof(reason));

        Status = TransactionStatus.Cancelled;
        _remarks.Add(TransactionRemark.CreateAppend($"Cancelled: {reason.Trim()}"));
    }

    public void AddSnapshot(WeightSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshots.Add(snapshot);
    }

    public void AddPdfLog(PdfLog pdfLog)
    {
        ArgumentNullException.ThrowIfNull(pdfLog);
        _pdfLogs.Add(pdfLog);
    }

    public void AppendRemark(string? remark, DateTime? createdAt = null)
    {
        if (string.IsNullOrWhiteSpace(remark))
            return;

        _remarks.Add(TransactionRemark.CreateAppend(remark, createdAt));
    }

    public bool IsPending() => Status == TransactionStatus.Pending;

    public bool IsCompleted() => Status == TransactionStatus.Completed;

    public bool IsCancelled() => Status == TransactionStatus.Cancelled;

    public void SetPurchaseOrderNumber(string? purchaseOrderNumber)
    {
        EnsurePendingForCommercialDetails();

        PurchaseOrderNumber = NormalizePurchaseOrderNumber(purchaseOrderNumber);
    }

    public void SetBagCount(int? bagCount)
    {
        EnsurePendingForCommercialDetails();

        BagCount = ValidateBagCount(bagCount);
    }

    public void UpdatePendingCommercialDetails(string? purchaseOrderNumber, int? bagCount)
    {
        EnsurePendingForCommercialDetails();

        PurchaseOrderNumber = NormalizePurchaseOrderNumber(purchaseOrderNumber);
        BagCount = ValidateBagCount(bagCount);
    }

    public void AddBagLine(WeighTransactionBagLine line)
    {
        EnsurePendingForCommercialDetails();
        ArgumentNullException.ThrowIfNull(line);
        if (line.WeighTransactionId != Id)
            throw new InvalidOperationException("Bag line belongs to another transaction.");
        if (_bagLines.Any(x => x.BagId == line.BagId))
            throw new InvalidOperationException("The same bag type cannot be added twice.");
        _bagLines.Add(line);
        BagCount = _bagLines.Sum(x => x.Count);
    }

    private decimal CalculateNetWeight()
    {
        if (!SecondWeight.HasValue)
            throw new InvalidOperationException("Second weight is not available.");

        var first = new Weight(FirstWeight);
        var second = new Weight(SecondWeight.Value);

        return Weight.AbsoluteDifference(first, second).Value;
    }

    private static decimal RoundWeight(decimal value)
    {
        return decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    private static string ValidateRequired(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Value is required.", paramName);

        return value.Trim();
    }

    private static string? NormalizeOptional(string? value)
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

    private static int? ValidateBagCount(int? value)
    {
        if (value.HasValue && value.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Bag Count cannot be negative.");

        return value;
    }

    private void EnsurePendingForCommercialDetails()
    {
        if (Status != TransactionStatus.Pending)
            throw new InvalidOperationException("Only pending transactions can be edited.");
    }

    private static string VehicleNumberValue(string value)
    {
        return new ValueObjects.VehicleNumber(value).Value;
    }

    public void SetDirectionOption(int directionOptionId, string directionOptionName)
    {
        if (directionOptionId <= 0)
            throw new ArgumentOutOfRangeException(nameof(directionOptionId));

        if (string.IsNullOrWhiteSpace(directionOptionName))
            throw new ArgumentException("Direction option name is required.", nameof(directionOptionName));

        DirectionOptionId = directionOptionId;
        DirectionOptionName = directionOptionName.Trim();
    }
}
