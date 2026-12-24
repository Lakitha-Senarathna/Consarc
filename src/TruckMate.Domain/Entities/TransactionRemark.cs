namespace TruckMate.Domain.Entities;

public sealed class TransactionRemark
{
    public long Id { get; private set; }
    public long WeighTransactionId { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public bool IsInitial { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private TransactionRemark() { }

    private TransactionRemark(string text, bool isInitial, DateTime? createdAt = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Remark text is required.", nameof(text));

        Text = text.Trim();
        IsInitial = isInitial;
        CreatedAtUtc = createdAt ?? DateTime.Now;
    }

    public static TransactionRemark CreateInitial(string text, DateTime? createdAt = null) => new(text, true, createdAt);

    public static TransactionRemark CreateAppend(string text, DateTime? createdAt = null) => new(text, false, createdAt);
}
