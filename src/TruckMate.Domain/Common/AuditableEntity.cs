namespace TruckMate.Domain.Common;

public abstract class AuditableEntity<TId> : BaseEntity<TId>
{
    public DateTime CreatedAtUtc { get; protected set; }
    public string? CreatedBy { get; protected set; }
    public DateTime? LastModifiedAtUtc { get; protected set; }
    public string? LastModifiedBy { get; protected set; }

    public void SetCreated(string? createdBy = null, DateTime? createdAt = null)
    {
        CreatedAtUtc = createdAt ?? DateTime.Now;
        CreatedBy = createdBy;
    }

    public void SetModified(string? modifiedBy = null, DateTime? modifiedAt = null)
    {
        LastModifiedAtUtc = modifiedAt ?? DateTime.Now;
        LastModifiedBy = modifiedBy;
    }
}
