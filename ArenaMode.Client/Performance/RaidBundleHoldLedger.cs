using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ArenaMode.Performance;

/// <summary>Where a bundle hold that nobody would release comes from.</summary>
internal enum RaidBundleHoldSource
{
    /// <summary><c>PlayerBody.SlotView.CreateItemAsync</c> retains and drops the token.</summary>
    SlotView = 0,

    /// <summary><c>ObjectsFactory.Pools.AddToken</c> overwrote the token an overlapping load of the same key had stored.</summary>
    ReplacedPoolToken = 1,
}

/// <summary>What one raid's holds came to, reported once when the last of them is settled.</summary>
internal sealed class RaidBundleHoldSummary
{
    internal int CapturedSlotViews { get; set; }
    internal int CapturedPoolTokens { get; set; }
    internal int Released { get; set; }

    /// <summary>Somebody else had released the token in the meantime; it was left alone.</summary>
    internal int AlreadyReleased { get; set; }

    /// <summary>Still loading at the time limit: left as vanilla leaves it.</summary>
    internal int Abandoned { get; set; }

    internal int Failed { get; set; }

    /// <summary>Slot-view loads seen while this raid's world was tracked, whoever they belonged to.</summary>
    internal int LoadsSeen { get; set; }

    /// <summary>How many of those loads handed a token to the hook; zero with loads seen means the hook does not fire.</summary>
    internal int TokensSeen { get; set; }

    /// <summary>From the start of this raid's release to its last hold.</summary>
    internal float Seconds { get; set; }

    /// <summary>How long the holds were kept after the raid's world was gone, before their release began.</summary>
    internal float KeptSeconds { get; set; }

    internal int Captured => CapturedSlotViews + CapturedPoolTokens;
}

/// <summary>
/// The bundle holds of one raid each, kept at least until that raid's world is gone and then released exactly once, when
/// the caller says so. No Unity or EFT types, so the rules are testable: nothing is ever released while its world lives,
/// holds of one world are never released for another, raids are released oldest first and one at a time, a release that
/// has begun is finished (it can pause), an unfinished token is never released (its loading task would never complete), a
/// token somebody else released is not released again, a raid that holds nothing is dropped without being asked for, and
/// the work per call is bounded.
/// Not thread-safe on purpose: everything runs on the main thread.
/// </summary>
internal sealed class RaidBundleHoldLedger<TWorld, TToken>
    where TWorld : class
    where TToken : class
{
    /// <summary>Calls between the first one that saw the world gone and the first release: objects destroyed with the
    /// world live until the end of that frame.</summary>
    internal const int SettleTicks = 3;

    /// <summary>Releases per call, over all raids: the bundles behind them are unloaded synchronously by the game's next
    /// update.</summary>
    internal const int ReleasesPerTick = 32;

    /// <summary>Release cost per call, over all raids (a token costs its bundle count). One token is always allowed.</summary>
    internal const int CostPerTick = 400;

    /// <summary>How long an unfinished token may finish after the world is gone before it is left alone. A raid whose
    /// release begins later than this leaves a token that is still loading at once: it is stuck.</summary>
    internal const float UnfinishedLimitSeconds = 60f;

    private sealed class Entry
    {
        internal TWorld World;
        internal readonly List<TToken> Tokens = new();
        internal readonly HashSet<TToken> Known = new(IdentityComparer.Instance);
        internal readonly RaidBundleHoldSummary Summary = new();
        internal int GoneTicks;
        internal float GoneAt, ReleaseStartedAt;
        internal bool Gone, Releasing;
    }

    private sealed class IdentityComparer : IEqualityComparer<TToken>
    {
        internal static readonly IdentityComparer Instance = new();
        public bool Equals(TToken x, TToken y) => ReferenceEquals(x, y);
        public int GetHashCode(TToken obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private readonly Func<TWorld, bool> _isGone;
    private readonly Func<TToken, bool> _isFinished;
    private readonly Func<TToken, bool> _isReleased;
    private readonly Action<TToken> _release;
    private readonly Func<TToken, int> _cost;
    private readonly List<Entry> _entries = new();
    private int _releasesLeft, _costLeft;

    internal RaidBundleHoldLedger(Func<TWorld, bool> isGone, Func<TToken, bool> isFinished,
        Func<TToken, bool> isReleased, Action<TToken> release, Func<TToken, int> cost = null)
    {
        _isGone = isGone ?? throw new ArgumentNullException(nameof(isGone));
        _isFinished = isFinished ?? throw new ArgumentNullException(nameof(isFinished));
        _isReleased = isReleased ?? throw new ArgumentNullException(nameof(isReleased));
        _release = release ?? throw new ArgumentNullException(nameof(release));
        _cost = cost;
    }

    /// <summary>Nothing is held and nothing waits: the caller's per-frame tick costs this one read.</summary>
    internal bool IsEmpty => _entries.Count == 0;

    internal int HeldFor(TWorld world) => Find(world)?.Tokens.Count ?? 0;

    /// <summary>Raids whose world is gone and whose holds are still kept or are being released.</summary>
    internal int KeptRaids => Count(gone: true, out _);

    /// <summary>The holds of those raids.</summary>
    internal int KeptHolds { get { Count(gone: true, out int holds); return holds; } }

    /// <summary>A tracked world has not been seen gone yet.</summary>
    internal bool HasLiveWorld => Count(gone: false, out _) > 0;

    /// <summary>A raid's release has begun and is not finished.</summary>
    internal bool IsReleasing
    {
        get
        {
            foreach (var entry in _entries)
                if (entry.Releasing) return true;
            return false;
        }
    }

    internal void CountLoad(TWorld world, bool tokenSeen)
    {
        var entry = Find(world);
        if (entry == null) return;
        entry.Summary.LoadsSeen++;
        if (tokenSeen) entry.Summary.TokensSeen++;
    }

    /// <summary>Starts an (empty) list for a living raid world; repeated calls change nothing.</summary>
    internal void Track(TWorld world)
    {
        if (world == null || _isGone(world) || Find(world) != null) return;
        _entries.Add(new Entry { World = world });
    }

    /// <summary>Keeps one hold until its world is gone. False: not tracked, gone, already released or already kept.</summary>
    internal bool Add(TWorld world, TToken token, RaidBundleHoldSource source)
    {
        if (token == null) return false;
        var entry = Find(world);
        if (entry == null || _isGone(world) || _isReleased(token) || !entry.Known.Add(token)) return false;
        entry.Tokens.Add(token);
        if (source == RaidBundleHoldSource.SlotView) entry.Summary.CapturedSlotViews++;
        else entry.Summary.CapturedPoolTokens++;
        return true;
    }

    /// <summary>
    /// One step. <paramref name="releaseOldest"/> lets the release of the oldest raid whose world is gone begin (it is
    /// ignored while that raid has not settled, so the caller repeats it until <see cref="IsReleasing"/>); a release that
    /// has begun goes on in every call, whatever that flag says. With <paramref name="paused"/> nothing is released and
    /// nothing begins in this call; worlds are still seen gone. <paramref name="released"/> sees every token right after
    /// its release.
    /// </summary>
    /// <returns>The summary of a raid whose last hold was settled in this call, otherwise null.</returns>
    internal RaidBundleHoldSummary Tick(float now, bool releaseOldest, bool paused, Action<TToken> released = null)
    {
        _releasesLeft = ReleasesPerTick;
        _costLeft = CostPerTick;
        RaidBundleHoldSummary summary = null;
        bool oldestSeen = false;
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (!entry.Gone)
            {
                if (!_isGone(entry.World)) continue;
                entry.Gone = true;
                entry.GoneAt = now;
                entry.World = null; // the managed shell of a destroyed world is not worth keeping
            }

            bool settled = entry.GoneTicks >= SettleTicks || ++entry.GoneTicks >= SettleTicks;
            if (summary != null) continue; // at most one summary per call
            if (settled && !entry.Releasing && entry.Tokens.Count == 0)
            {
                // Nothing is held for this raid: there is nothing to keep, to ask about or to release.
                _entries.RemoveAt(i--);
                entry.Summary.KeptSeconds = now - entry.GoneAt;
                summary = entry.Summary;
                continue;
            }

            if (oldestSeen) continue; // one raid at a time, the oldest first; younger ones only age
            oldestSeen = true;
            if (!settled || paused) continue;
            if (!entry.Releasing)
            {
                if (!releaseOldest) continue;
                entry.Releasing = true;
                entry.ReleaseStartedAt = now;
            }

            ReleaseSome(entry, now, released);
            if (entry.Tokens.Count > 0) continue;
            _entries.RemoveAt(i--);
            entry.Summary.KeptSeconds = entry.ReleaseStartedAt - entry.GoneAt;
            entry.Summary.Seconds = now - entry.ReleaseStartedAt;
            summary = entry.Summary; // no younger raid is touched in this call
        }

        return summary;
    }

    private void ReleaseSome(Entry entry, float now, Action<TToken> released)
    {
        bool expired = now - entry.GoneAt >= UnfinishedLimitSeconds;
        int kept = 0;
        var tokens = entry.Tokens;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            bool settled = false, wasReleased = false;
            if (_releasesLeft > 0 && _costLeft > 0)
            {
                try
                {
                    if (_isReleased(token))
                    {
                        entry.Summary.AlreadyReleased++;
                        settled = true;
                    }
                    else if (_isFinished(token))
                    {
                        // Settled first: a release that throws must not be tried again.
                        settled = true;
                        _releasesLeft--;
                        _costLeft -= _cost?.Invoke(token) ?? 1;
                        _release(token);
                        wasReleased = true;
                        entry.Summary.Released++;
                        released?.Invoke(token);
                    }
                    else if (expired)
                    {
                        entry.Summary.Abandoned++;
                        settled = true;
                    }
                }
                catch (Exception)
                {
                    if (!wasReleased) entry.Summary.Failed++;
                    settled = true;
                }
            }

            if (!settled) tokens[kept++] = token;
        }

        tokens.RemoveRange(kept, tokens.Count - kept);
    }

    /// <summary>Every hold still kept, of living and of finished raids (for the measurement report).</summary>
    internal void VisitHeld(Action<TToken> visit)
    {
        foreach (var entry in _entries)
        foreach (var token in entry.Tokens)
            visit(token);
    }

    private int Count(bool gone, out int holds)
    {
        int raids = 0;
        holds = 0;
        foreach (var entry in _entries)
        {
            if (entry.Gone != gone) continue;
            raids++;
            holds += entry.Tokens.Count;
        }

        return raids;
    }

    private Entry Find(TWorld world)
    {
        if (world == null) return null;
        foreach (var entry in _entries)
            if (ReferenceEquals(entry.World, world)) return entry;
        return null;
    }
}
