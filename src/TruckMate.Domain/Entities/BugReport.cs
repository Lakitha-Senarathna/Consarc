using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class BugReport : AuditableEntity<long>
{
    public int ReportedByUserId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public string? Notes { get; private set; }
    public BugReportStatus Status { get; private set; }
    public DateTime ReportedAtUtc { get; private set; }

    private BugReport() { }

    public BugReport(
        int reportedByUserId,
        string title,
        string description,
        string? notes,
        DateTime reportedAtUtc)
    {
        if (reportedByUserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(reportedByUserId));

        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));

        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Description is required.", nameof(description));

        ReportedByUserId = reportedByUserId;
        Title = title.Trim();
        Description = description.Trim();
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Status = BugReportStatus.Open;
        ReportedAtUtc = reportedAtUtc;
    }

    public void UpdateStatus(BugReportStatus status, string? notes)
    {
        Status = status;
        Notes = string.IsNullOrWhiteSpace(notes) ? Notes : notes.Trim();
    }
}