namespace TruckMate.Domain.Enums;

public enum ErpSyncOperationType
{
    CompletedWeighTransaction = 1,

    /// <summary>Gate Pass flow: the first weight (ERP gross) posted to the gross endpoint.</summary>
    GatePassGross = 2,

    /// <summary>Gate Pass flow: the second weight (ERP tare) posted against the ERP record created by the gross.</summary>
    GatePassTare = 3
}
