namespace TruckMate.Infrastructure.Persistence.LocalDb;

/// <summary>Why LocalDB or the Consarc database could not be made ready. Each kind has its own operator-facing message.</summary>
public enum LocalDbFailureKind
{
    InvalidConfiguration = 1,
    UnsupportedOperatingSystem = 2,
    LocalDbNotInstalled = 3,
    InstanceUnavailable = 4,
    InstanceCouldNotStart = 5,
    FolderNotAccessible = 6,
    OwnedByAnotherWindowsAccount = 7,
    FilesCannotBeAttached = 8,
    UnknownExistingFiles = 9,
    OrphanLogFile = 10,
    DatabaseFilesMissing = 11,
    DatabaseNotOnline = 12,
    CreateFailed = 13,
    InitializationBusy = 14,
    DatabaseRegisteredElsewhere = 15
}

/// <summary>
/// Raised when LocalDB or the Consarc database cannot be prepared. <see cref="Exception.Message"/> is written for the
/// operator (clear, no stack traces); the technical cause stays in <see cref="Exception.InnerException"/> for the log.
/// Nothing is created, replaced or deleted when this is thrown for an existing database.
/// </summary>
public sealed class LocalDbException : Exception
{
    public LocalDbException(LocalDbFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public LocalDbFailureKind Kind { get; }
}
