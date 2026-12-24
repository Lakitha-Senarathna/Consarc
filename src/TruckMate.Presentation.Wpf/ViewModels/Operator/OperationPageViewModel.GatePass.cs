using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

/// <summary>
/// Operation page: the plain ON / OFF indication of the ERP Gate Pass integration and the choice between several open
/// transactions of one vehicle. Proceed itself always checks the LOCAL database first (see ProceedCoreAsync).
/// </summary>
public sealed partial class OperationPageViewModel
{
    private static readonly DialogService TransactionChoiceDialogs = new();

    private string _gatePassModeText = string.Empty;
    private string _gatePassModeKind = "Off";
    private string _proceedGuideText = ProceedGuideWithoutErp;

    private const string ProceedGuideWithoutErp =
        "Enter vehicle number → Proceed. A vehicle with a Pending Second Weight goes straight to its Second Weight; " +
        "otherwise a new First Weight starts. Nothing is sent to the ERP.";

    private const string ProceedGuideWithErp =
        "Enter vehicle number → Proceed. A vehicle with a Pending Second Weight goes straight to its Second Weight " +
        "(no new Gate Pass lookup). Otherwise the First Weight screen asks the ERP for the vehicle's Gate Pass, " +
        "and it cannot be saved without a verified one.";

    public string GatePassModeText
    {
        get => _gatePassModeText;
        private set => SetProperty(ref _gatePassModeText, value);
    }

    /// <summary>"On", "Off" or "Problem" (switched on but not usable).</summary>
    public string GatePassModeKind
    {
        get => _gatePassModeKind;
        private set => SetProperty(ref _gatePassModeKind, value);
    }

    public string ProceedGuideText
    {
        get => _proceedGuideText;
        private set => SetProperty(ref _proceedGuideText, value);
    }

    private async Task RefreshGatePassModeAsync()
    {
        try
        {
            var mode = await _transactionService.GetGatePassModeAsync();
            if (!mode.IsEnabled)
            {
                GatePassModeKind = "Off";
                GatePassModeText = "ERP Gate Pass: OFF — weighing without the ERP";
                ProceedGuideText = ProceedGuideWithoutErp;
            }
            else if (!mode.IsConfigured)
            {
                GatePassModeKind = "Problem";
                GatePassModeText = "ERP Gate Pass: ON but not usable — First Weight is blocked";
                ProceedGuideText = (mode.ConfigurationProblem ?? "The ERP connection is not configured.") +
                                   " A Super Admin must fix the ERP settings before a new First Weight can be saved.";
            }
            else
            {
                GatePassModeKind = "On";
                GatePassModeText = "ERP Gate Pass: ON — a verified Gate Pass is required for every First Weight";
                ProceedGuideText = ProceedGuideWithErp;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GatePassModeKind = "Problem";
            GatePassModeText = "ERP Gate Pass: status unknown";
            ProceedGuideText = ProceedGuideWithErp;
            await LogSafelyAsync(
                _exceptionLogger, ex, "Gate Pass mode could not be shown", nameof(RefreshGatePassModeAsync),
                new ExceptionLogContext { MethodName = nameof(RefreshGatePassModeAsync) });
        }
    }

    /// <summary>
    /// Several open transactions of one vehicle: the operator picks one (never an arbitrary choice). Returns null when
    /// cancelled. Normally the database allows only one open transaction per vehicle, so this is a safety net.
    /// </summary>
    private static long? ChooseOpenTransaction(IReadOnlyList<PendingTransactionListItemDto> candidates)
    {
        if (candidates.Count < 2)
            return candidates.Count == 1 ? candidates[0].Id : null;

        var labels = candidates
            .Select(x => $"{x.TransactionNumber}   ·   Gate Pass {x.GatePassDisplay}   ·   1st weight {x.FirstWeight:N0} kg at {x.FirstWeightDateTimeUtc:yyyy-MM-dd HH:mm}")
            .ToList();
        var index = TransactionChoiceDialogs.Choose(
            $"This vehicle has {candidates.Count} transactions waiting for a Second Weight. Choose the one to continue.",
            "Choose transaction",
            labels);
        return index is int chosen && chosen >= 0 && chosen < candidates.Count ? candidates[chosen].Id : null;
    }
}
