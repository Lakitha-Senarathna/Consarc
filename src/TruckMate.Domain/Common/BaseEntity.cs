namespace TruckMate.Domain.Common;

public abstract class BaseEntity<TKey> : Entity
{
    public TKey Id { get; protected set; } = default!;
}