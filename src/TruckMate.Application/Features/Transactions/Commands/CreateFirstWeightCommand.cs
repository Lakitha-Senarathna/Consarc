using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Transactions.Commands;

public sealed class CreateFirstWeightCommand
{
    public string TransactionNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public DirectionType DirectionType { get; init; }

    public int? DirectionOptionId { get; init; }
    public string? DirectionOptionName { get; init; }

    public int SupplierId { get; init; }
    public string? SupplierName { get; init; }
    public int MaterialId { get; init; }
    public string? MaterialName { get; init; }
    public int? TransporterId { get; init; }
    public int? DriverId { get; init; }

    public string? DriverName { get; init; }
    public string? JobNo { get; init; }
    public string? PurchaseOrderNumber { get; init; }
    public int? BagCount { get; init; }
    public IReadOnlyList<TruckMate.Application.DTOs.Transactions.BagLineInputDto> BagLines { get; init; } = Array.Empty<TruckMate.Application.DTOs.Transactions.BagLineInputDto>();

    public decimal? ManualWeight { get; init; }
    public bool IsManualEntry { get; init; }

    public string? Remarks { get; init; }

    /// <summary>
    /// The server-issued id of the verified ERP Gate Pass for this vehicle. Required whenever the ERP Gate Pass integration
    /// is enabled; the Gate Pass, flow, direction and record come from the verification, never from this command.
    /// </summary>
    public Guid? GatePassVerificationId { get; init; }

    public bool AutoPrintFirstWeight { get; init; } = true;
    public bool CaptureSnapshots { get; init; }

    public TicketPrintMode PrintMode { get; init; } = TicketPrintMode.Split;
}


//using TruckMate.Domain.Enums;

//namespace TruckMate.Application.Features.Transactions.Commands;

//public sealed class CreateFirstWeightCommand
//{
//    public string TransactionNumber { get; init; } = string.Empty;
//    public string VehicleNumber { get; init; } = string.Empty;
//    public DirectionType DirectionType { get; init; }
//    public int SupplierId { get; init; }
//    public int MaterialId { get; init; }
//    public int? TransporterId { get; init; }
//    public int? DriverId { get; init; }
//    public string? DriverName { get; init; }
//    public decimal? ManualWeight { get; init; }
//    public bool IsManualEntry { get; init; }
//    public string? Remarks { get; init; }
//    public bool AutoPrintFirstWeight { get; init; }
//    public bool CaptureSnapshots { get; init; }
//}
