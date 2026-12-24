namespace TruckMate.Application.Anpr;

public enum AnprFieldAction
{
    /// <summary>Do nothing (locked, duplicate, stale, already showing that plate, or not usable).</summary>
    Ignore = 0,
    /// <summary>Put the plate into the vehicle number field (field is empty or still holds an earlier ANPR value).</summary>
    FillField = 1,
    /// <summary>The operator already owns the field: offer the plate as a suggestion only.</summary>
    ShowSuggestion = 2
}

public readonly record struct AnprFieldDecision(AnprFieldAction Action, string Plate)
{
    public static AnprFieldDecision Ignore { get; } = new(AnprFieldAction.Ignore, string.Empty);
}

/// <summary>
/// Decides what a detected plate may do to the First Weight vehicle number field. Holds the per-form state
/// (<see cref="IsVehicleNumberManuallyEdited"/>, the current suggestion, the lock, the stale-plate memory) and contains no UI
/// code, so the rules can be tested without WPF. All members are thread-safe, but the owner is expected to call them on the
/// UI thread so decisions are ordered with the operator's keystrokes.
/// </summary>
/// <remarks>
/// Rules:
/// <list type="bullet">
/// <item>Empty, untouched field: the plate fills it.</item>
/// <item>Field still holding the previous ANPR value and never edited by the operator: a newer plate replaces it.</item>
/// <item>Operator edited the field (or typed into it): never overwritten; a different plate becomes a suggestion.</item>
/// <item>Locked (a weighing is being opened, saved or has been saved): every plate is ignored.</item>
/// <item><see cref="StartNewForm"/> clears the manual-edit state so the next vehicle can be filled.</item>
/// <item>Stale plates: the vehicle that was just weighed is still in front of the camera when the next form opens. Its plate
/// is neither filled nor suggested until a different vehicle is seen or the camera has not reported it for
/// <see cref="StalePlateWindow"/>. A detection that is older than <see cref="MaxDetectionAge"/> when it reaches the screen
/// (UI was busy) is dropped too.</item>
/// </list>
/// Manual entry always has priority: none of the stale rules ever blocks or alters what the operator types.
/// </remarks>
public sealed class AnprVehicleNumberCoordinator
{
    public static readonly TimeSpan DefaultStalePlateWindow = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan DefaultMaxDetectionAge = TimeSpan.FromSeconds(15);

    private readonly object _sync = new();
    private readonly Func<DateTime> _utcNow;
    private bool _manuallyEdited;
    private string? _anprSuppliedValue;
    private string? _suggestion;
    private string? _stalePlate;
    private DateTime _stalePlateSeenUtc;
    private TimeSpan _stalePlateWindow;
    private int _lockDepth;

    public AnprVehicleNumberCoordinator(
        Func<DateTime>? utcNow = null,
        TimeSpan? stalePlateWindow = null,
        TimeSpan? maxDetectionAge = null)
    {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _stalePlateWindow = stalePlateWindow ?? DefaultStalePlateWindow;
        MaxDetectionAge = maxDetectionAge ?? DefaultMaxDetectionAge;
    }

    /// <summary>
    /// How long the plate of the vehicle just weighed stays suppressed after the camera last reported it. It can be changed at
    /// any time (the screens do this when the duration is saved); the new value applies to the very next detection.
    /// </summary>
    public TimeSpan StalePlateWindow
    {
        get { lock (_sync) return _stalePlateWindow; }
        set
        {
            if (value <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(value), "The stale plate window must be positive.");

            lock (_sync) _stalePlateWindow = value;
        }
    }

    /// <summary>Detections older than this when they reach the screen are discarded.</summary>
    public TimeSpan MaxDetectionAge { get; }

    /// <summary>True once the operator typed into or cleared the field for the current form.</summary>
    public bool IsVehicleNumberManuallyEdited
    {
        get { lock (_sync) return _manuallyEdited; }
    }

    /// <summary>A detected plate that was not applied because the operator owns the field; null when none.</summary>
    public string? Suggestion
    {
        get { lock (_sync) return _suggestion; }
    }

    public bool IsLocked
    {
        get { lock (_sync) return _lockDepth > 0; }
    }

    /// <summary>The plate currently suppressed as stale (vehicle already weighed), or null.</summary>
    public string? StalePlate
    {
        get { lock (_sync) return _stalePlate; }
    }

    /// <summary>
    /// Evaluates a detected plate. <paramref name="plate"/> must already be normalised
    /// (see <see cref="AnprPlateNormalizer"/>); <paramref name="currentFieldText"/> is the text currently in the field and
    /// <paramref name="detectedAtUtc"/> is when the camera reported it. When the result is
    /// <see cref="AnprFieldAction.FillField"/> the caller must apply the plate without reporting it as an operator edit.
    /// </summary>
    public AnprFieldDecision OnPlateDetected(string plate, string? currentFieldText, DateTime? detectedAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(plate))
            return AnprFieldDecision.Ignore;

        lock (_sync)
        {
            if (_lockDepth > 0)
                return AnprFieldDecision.Ignore;

            var now = _utcNow();

            if (detectedAtUtc is { } detectedAt && now - detectedAt > MaxDetectionAge)
                return AnprFieldDecision.Ignore;

            if (_stalePlate is not null)
            {
                if (_stalePlate == plate && now - _stalePlateSeenUtc < _stalePlateWindow)
                {
                    // Same vehicle still in view: keep the suppression sliding so it lasts as long as the camera sees it.
                    _stalePlateSeenUtc = now;
                    return AnprFieldDecision.Ignore;
                }

                // A different vehicle arrived (or the old one was out of sight long enough): nothing is stale any more.
                _stalePlate = null;
            }

            var current = AnprPlateNormalizer.NormalizeForComparison(currentFieldText);

            if (!_manuallyEdited)
            {
                var fieldIsEmpty = current.Length == 0;
                var fieldHoldsAnprValue = _anprSuppliedValue is not null && current == _anprSuppliedValue;

                if (fieldIsEmpty || fieldHoldsAnprValue)
                {
                    _suggestion = null;

                    if (current == plate)
                    {
                        _anprSuppliedValue = plate;
                        return AnprFieldDecision.Ignore;
                    }

                    _anprSuppliedValue = plate;
                    return new AnprFieldDecision(AnprFieldAction.FillField, plate);
                }
            }

            // The operator owns the field (or it holds content ANPR did not supply): never overwrite it.
            if (current == plate)
            {
                _suggestion = null;
                return AnprFieldDecision.Ignore;
            }

            if (_suggestion == plate)
                return AnprFieldDecision.Ignore;

            _suggestion = plate;
            return new AnprFieldDecision(AnprFieldAction.ShowSuggestion, plate);
        }
    }

    /// <summary>The operator changed the field text (typing, paste, clear or "Use Detected Number").</summary>
    public void OnOperatorEdit(string? newText)
    {
        lock (_sync)
        {
            _manuallyEdited = true;
            _anprSuppliedValue = null;

            if (_suggestion is not null && AnprPlateNormalizer.NormalizeForComparison(newText) == _suggestion)
                _suggestion = null;
        }
    }

    /// <summary>
    /// A new form/transaction is starting: ANPR may populate it again. Does not change the lock.
    /// <paramref name="handledVehicleNumber"/> is the vehicle whose weighing was just completed (or null if nothing was
    /// weighed); the camera is still likely to see it, so its plate is treated as stale for <see cref="StalePlateWindow"/>.
    /// </summary>
    public void StartNewForm(string? handledVehicleNumber = null)
    {
        lock (_sync)
        {
            _manuallyEdited = false;
            _anprSuppliedValue = null;
            _suggestion = null;

            var handled = AnprPlateNormalizer.NormalizeForComparison(handledVehicleNumber);
            if (handled.Length > 0)
            {
                _stalePlate = handled;
                _stalePlateSeenUtc = _utcNow();
            }
        }
    }

    /// <summary>
    /// Freezes the field: used while a weighing is being opened, saved, or has been saved. Calls nest; every
    /// <see cref="Lock"/> needs one <see cref="Unlock"/>. A suggestion that is showing is withdrawn.
    /// </summary>
    public void Lock()
    {
        lock (_sync)
        {
            _lockDepth++;
            _suggestion = null;
        }
    }

    public void Unlock()
    {
        lock (_sync)
        {
            if (_lockDepth > 0)
                _lockDepth--;
        }
    }
}
