namespace TruckMate.Domain.Entities;

public sealed class TransactionCounter
{
    private TransactionCounter()
    {
    }

    public TransactionCounter(int yearValue, int lastSequence)
    {
        YearValue = yearValue;
        LastSequence = lastSequence;
    }

    public int Id { get; private set; }
    public int YearValue { get; private set; }
    public int LastSequence { get; set; }
}