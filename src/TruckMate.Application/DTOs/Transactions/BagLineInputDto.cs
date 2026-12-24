namespace TruckMate.Application.DTOs.Transactions;

public sealed record BagLineInputDto(int BagId, int Count);

public sealed record TransactionBagLineDto(
    int BagId,
    string BagCode,
    string BagName,
    int Count,
    decimal UnitWeightGrams,
    decimal DeductionKilograms,
    bool IsFirstWeightLine);

public sealed record ActiveBagOptionDto(int Id, string Code, string Name, decimal UnitWeightGrams);
