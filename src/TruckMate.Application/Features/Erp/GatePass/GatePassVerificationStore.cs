using System.Collections.Concurrent;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>
/// In-memory, single-use store of verified Gate Passes. A First Weight can only be saved with an id from here, so an old,
/// cached or another vehicle's Gate Pass can never be reused by accident. A restart simply requires a new lookup.
/// </summary>
public sealed class GatePassVerificationStore : IGatePassVerificationStore
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lifetime;

    public GatePassVerificationStore(TimeProvider? timeProvider = null, TimeSpan? lifetime = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lifetime = lifetime ?? DefaultLifetime;
    }

    public void Register(GatePassVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);
        Purge();
        _entries[verification.Id] = new Entry(verification, _timeProvider.GetUtcNow() + _lifetime);
    }

    public GatePassVerification? Peek(Guid id)
    {
        if (!_entries.TryGetValue(id, out var entry))
            return null;

        if (entry.IsUsed || entry.ExpiresAt <= _timeProvider.GetUtcNow())
            return null;

        return entry.Verification;
    }

    public bool TryConsume(Guid id)
    {
        if (!_entries.TryGetValue(id, out var entry) || entry.ExpiresAt <= _timeProvider.GetUtcNow())
            return false;

        lock (entry)
        {
            if (entry.IsUsed)
                return false;

            entry.IsUsed = true;
            return true;
        }
    }

    public void Invalidate(Guid id) => _entries.TryRemove(id, out _);

    private void Purge()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var pair in _entries)
        {
            if (pair.Value.ExpiresAt <= now)
                _entries.TryRemove(pair.Key, out _);
        }
    }

    private sealed class Entry
    {
        public Entry(GatePassVerification verification, DateTimeOffset expiresAt)
        {
            Verification = verification;
            ExpiresAt = expiresAt;
        }

        public GatePassVerification Verification { get; }
        public DateTimeOffset ExpiresAt { get; }
        public bool IsUsed { get; set; }
    }
}
