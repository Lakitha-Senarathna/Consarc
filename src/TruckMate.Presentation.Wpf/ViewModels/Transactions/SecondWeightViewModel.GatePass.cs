using TruckMate.Application.DTOs.Transactions;

namespace TruckMate.Presentation.Wpf.ViewModels.Transactions;

/// <summary>ERP Gate Pass details of the pending transaction, shown read-only on the Second Weight screen.</summary>
public sealed partial class SecondWeightViewModel
{
    private string _gatePassNumber = string.Empty;
    private string _erpRecordNumber = string.Empty;
    private string _erpFlowText = string.Empty;

    public bool HasGatePass => !string.IsNullOrWhiteSpace(_gatePassNumber);

    /// <summary>A PO number is only asked for on transactions that have no ERP Gate Pass (weighed before the integration).</summary>
    public bool ShowPurchaseOrder => !HasGatePass;

    public string GatePassNumber
    {
        get => _gatePassNumber;
        private set
        {
            if (SetProperty(ref _gatePassNumber, value))
            {
                OnPropertyChanged(nameof(HasGatePass));
                OnPropertyChanged(nameof(ShowPurchaseOrder));
                OnPropertyChanged(nameof(CommercialDetailsHint));
            }
        }
    }

    /// <summary>The ERP record the first weight created. Empty until that first weight has reached the ERP.</summary>
    public string ErpRecordNumber
    {
        get => _erpRecordNumber;
        private set
        {
            if (SetProperty(ref _erpRecordNumber, value))
                OnPropertyChanged(nameof(ErpRecordText));
        }
    }

    public string ErpRecordText => string.IsNullOrWhiteSpace(_erpRecordNumber)
        ? "Assigned when the first weight reaches the ERP"
        : _erpRecordNumber;

    public string ErpFlowText
    {
        get => _erpFlowText;
        private set => SetProperty(ref _erpFlowText, value);
    }

    private void LoadGatePassDetails(WeighTransactionDto dto)
    {
        GatePassNumber = dto.GatePassNumber ?? string.Empty;
        ErpRecordNumber = dto.ErpRecordNumber ?? string.Empty;

        var flow = string.IsNullOrWhiteSpace(dto.ErpOperationCode)
            ? dto.ErpFlow
            : $"{dto.ErpFlow} / {dto.ErpOperationCode}";
        ErpFlowText = dto.HasGatePass
            ? string.IsNullOrWhiteSpace(dto.TransferNumber) ? flow ?? string.Empty : $"{flow} · transfer {dto.TransferNumber}"
            : string.Empty;
    }
}
