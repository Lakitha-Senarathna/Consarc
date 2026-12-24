using TruckMate.Application.Abstractions.Persistence;

namespace TruckMate.Infrastructure.Persistence;

public sealed class SqlServerDatabaseFailureClassifier : IDatabaseFailureClassifier
{
    private static readonly IReadOnlyDictionary<string, DatabaseFailureKind> ConstraintMap =
        new Dictionary<string, DatabaseFailureKind>(StringComparer.OrdinalIgnoreCase)
        {
            ["UX_WeighTransactions_TransactionNumber"] = DatabaseFailureKind.DuplicateTransactionNumber,
            ["UX_WeighTransactions_OnePendingPerVehicle"] = DatabaseFailureKind.DuplicatePendingVehicle,
            ["UX_TransactionCounters_YearValue"] = DatabaseFailureKind.DuplicateTransactionCounterYear,
            ["IX_Suppliers_Name"] = DatabaseFailureKind.DuplicateSupplierName,
            ["IX_Materials_Name"] = DatabaseFailureKind.DuplicateMaterialName,
            ["UX_Materials_NormalizedCode"] = DatabaseFailureKind.DuplicateMaterialCode
        };

    public DatabaseFailureKind Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception.GetType().Name == "DbUpdateConcurrencyException")
            return DatabaseFailureKind.ConcurrencyConflict;

        var text = exception.ToString();
        foreach (var constraint in ConstraintMap)
        {
            if (text.Contains(constraint.Key, StringComparison.OrdinalIgnoreCase))
                return constraint.Value;
        }

        return DatabaseFailureKind.Unknown;
    }
}
