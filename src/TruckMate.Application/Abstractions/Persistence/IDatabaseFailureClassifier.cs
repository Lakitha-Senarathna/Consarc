namespace TruckMate.Application.Abstractions.Persistence;

public interface IDatabaseFailureClassifier
{
    DatabaseFailureKind Classify(Exception exception);
}
