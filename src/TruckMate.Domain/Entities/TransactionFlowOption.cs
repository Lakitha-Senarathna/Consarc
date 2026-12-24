namespace TruckMate.Domain.Entities;

public sealed class TransactionFlowOption
{
    public int Id { get; private set; }

    public string Direction { get; private set; } = string.Empty; // IN / OUT

    public string Name { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    private TransactionFlowOption() { }

    public TransactionFlowOption(string direction, string name)
    {
        Direction = direction.ToUpperInvariant();
        Name = name;
        IsActive = true;
    }

    public void Rename(string name)
    {
        Name = name;
    }

    public void Deactivate()
    {
        IsActive = false;
    }
}