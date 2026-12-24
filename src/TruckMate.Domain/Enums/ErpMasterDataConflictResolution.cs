namespace TruckMate.Domain.Enums;

public enum ErpMasterDataConflictResolution
{
    Unresolved = 0,
    KeepLocalAndSkipErp = 1,
    ConvertLocalToErpManaged = 2
}
