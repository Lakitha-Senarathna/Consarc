using TruckMate.Domain.Enums;

public sealed class DirectionOption
{
    public int Id { get; private set; }
    public DirectionType DirectionType { get; private set; }
    public string DisplayDirection { get; private set; } = string.Empty; // IN / OUT
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;

    private DirectionOption() { }

    public DirectionOption(DirectionType directionType, string displayDirection, string name)
    {
        DirectionType = directionType;
        DisplayDirection = displayDirection.Trim().ToUpperInvariant();
        Name = name.Trim();
        IsActive = true;
    }
}