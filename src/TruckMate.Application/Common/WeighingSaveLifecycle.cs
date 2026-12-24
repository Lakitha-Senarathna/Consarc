namespace TruckMate.Application.Common;

/// <summary>
/// Save/close state machine shared by the First Weight and Second Weight windows. It exists so the rule
/// "a window can't be closed while its save is running, and a completed weighing can't be saved again" is plain,
/// UI-free logic that the view models delegate to (and that can be unit tested without WPF).
/// </summary>
public sealed class WeighingSaveLifecycle
{
    public const string CloseBlockedMessage = "Saving is in progress. Please wait until it finishes before closing.";

    public bool IsSaving { get; private set; }

    /// <summary>True once the weighing was saved successfully. Save stays disabled from then on.</summary>
    public bool IsCompleted { get; private set; }

    public bool CanStartSave => !IsSaving && !IsCompleted;

    /// <summary>Closing (X button, Escape, Alt+F4, programmatic) is refused only while the save is running.</summary>
    public bool IsCloseBlocked => IsSaving;

    public bool TryBegin()
    {
        if (!CanStartSave)
            return false;

        IsSaving = true;
        return true;
    }

    /// <summary>The save was committed. Idempotent. The attempt itself ends with <see cref="EndAttempt"/>.</summary>
    public void MarkCompleted() => IsCompleted = true;

    /// <summary>Always called when the save routine finishes (success, validation failure, error or cancel).</summary>
    public void EndAttempt() => IsSaving = false;
}
