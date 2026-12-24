using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>One Gate Pass (or one ERP record of it) read from a lookup response, with the local checks already applied.</summary>
public sealed class GatePassCandidate
{
    public string VehicleNumber { get; init; } = string.Empty;
    public string GatePassNumber { get; init; } = string.Empty;
    public string? DriverName { get; init; }
    public string? SupplierName { get; init; }
    public string? Material { get; init; }
    public string? ErpFlow { get; init; }
    public string? OperationCode { get; init; }
    public string? TransferNumber { get; init; }
    public string? ErpRecordNumber { get; init; }
    public bool? ReadyToWeigh { get; init; }
    public string? NextWeight { get; init; }
    public string? State { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    /// <summary>"Collection" or "Dispatch" from the flow rule; null when no rule matched.</summary>
    public string? DocumentKind { get; init; }

    /// <summary>The local direction from the flow rule; null when no rule matched.</summary>
    public DirectionType? Direction { get; init; }

    /// <summary>Why this Gate Pass cannot be used for a First Weight. Null means it can.</summary>
    public string? BlockingReason { get; init; }

    public bool IsUsable => BlockingReason is null;

    /// <summary>One of several open ERP records of this pass (state shown to the operator, blocked when it cannot take a first weight).</summary>
    public GatePassCandidate ForRecord(string recordNumber, string? recordState, string? blockingReason) => new()
    {
        VehicleNumber = VehicleNumber,
        GatePassNumber = GatePassNumber,
        DriverName = DriverName,
        SupplierName = SupplierName,
        Material = Material,
        ErpFlow = ErpFlow,
        OperationCode = OperationCode,
        TransferNumber = TransferNumber,
        ErpRecordNumber = recordNumber,
        ReadyToWeigh = ReadyToWeigh,
        NextWeight = NextWeight,
        State = recordState,
        Warnings = Warnings,
        DocumentKind = DocumentKind,
        Direction = Direction,
        BlockingReason = BlockingReason ?? blockingReason
    };

    public GatePassCandidate WithBlockingReason(string reason) => new()
    {
        VehicleNumber = VehicleNumber,
        GatePassNumber = GatePassNumber,
        DriverName = DriverName,
        SupplierName = SupplierName,
        Material = Material,
        ErpFlow = ErpFlow,
        OperationCode = OperationCode,
        TransferNumber = TransferNumber,
        ErpRecordNumber = ErpRecordNumber,
        ReadyToWeigh = ReadyToWeigh,
        NextWeight = NextWeight,
        State = State,
        Warnings = Warnings,
        DocumentKind = DocumentKind,
        Direction = Direction,
        BlockingReason = BlockingReason ?? reason
    };

    public string DisplayText =>
        string.Join(" · ", new[] { GatePassNumber, ErpRecordNumber, State, SupplierName, Material }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
}

public enum GatePassLookupStatus
{
    /// <summary>Exactly one usable Gate Pass: verified and ready for the First Weight.</summary>
    Verified = 1,

    /// <summary>Several usable records: the operator must choose one.</summary>
    NeedsSelection = 2,

    /// <summary>The ERP has no active Gate Pass for this vehicle.</summary>
    NotFound = 3,

    /// <summary>The ERP answered, but the Gate Pass cannot be used yet (not ready, wrong vehicle, unmapped flow...).</summary>
    Blocked = 4,

    /// <summary>The ERP could not be reached or answered with a server error.</summary>
    Unavailable = 5,

    /// <summary>The integration is not enabled: weighing works without a Gate Pass.</summary>
    NotRequired = 6,

    /// <summary>The ERP integration is switched on but not usable (missing connection settings).</summary>
    NotConfigured = 7
}

/// <summary>A Gate Pass the server has verified for one vehicle. Created only by the lookup service.</summary>
public sealed class GatePassVerification
{
    public Guid Id { get; init; }
    public string VehicleNumber { get; init; } = string.Empty;
    public string GatePassNumber { get; init; } = string.Empty;
    public string DocumentKind { get; init; } = GatePassDocumentKind.Collection;
    public DirectionType Direction { get; init; }
    public string? ErpFlow { get; init; }
    public string? OperationCode { get; init; }
    public string? TransferNumber { get; init; }
    public string? ErpRecordNumber { get; init; }
    public string? DriverName { get; init; }
    public string? SupplierName { get; init; }
    public string? Material { get; init; }
    public int ConfigVersion { get; init; }
    public int VerifiedByUserId { get; init; }
    public DateTime VerifiedAt { get; init; }
}

public sealed class GatePassLookupOutcome
{
    public GatePassLookupStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<GatePassCandidate> Candidates { get; init; } = Array.Empty<GatePassCandidate>();

    /// <summary>Set when <see cref="Status"/> is Verified.</summary>
    public GatePassVerification? Verification { get; init; }

    public bool IsVerified => Status == GatePassLookupStatus.Verified && Verification is not null;
}

/// <summary>What the integration currently demands of the operator.</summary>
public sealed class GatePassModeInfo
{
    public bool IsEnabled { get; init; }
    public bool IsConfigured { get; init; }
    public string? ConfigurationProblem { get; init; }
    public int ConfigVersion { get; init; }
}
