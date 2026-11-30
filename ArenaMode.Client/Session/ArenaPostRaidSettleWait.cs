using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArenaMode.Session;

/// <summary>
/// The wait that replaces a refused Arena start while PitFireTeam's post-raid finalization window of
/// the previous Arena raid is still running (docs/reviews/PFT-SETTLE-WAIT-20261130.md).
///
/// The window itself is the server's profile protection and is NOT touched here: the server never
/// arms inside it and still refuses a raid-start that arrives inside it. All this class decides is
/// whether the CLIENT should hold the start back for the remaining time, instead of arming, being
/// refused and showing EFT's blocking error dialog. It is Unity-free so the xunit suite and the
/// harnesses run the real code.
///
/// Shape: <c>ArenaLocalRaidStartedPatch.Prefix</c> asks <see cref="Plan"/> after the ping and before
/// anything is armed; with a plan it returns an asynchronous task (<see cref="WaitThenStartAsync{T}"/>)
/// that waits without blocking the main thread, then calls the patched <c>LocalRaidStarted</c> again,
/// so the complete patched path (Prefix, original, Postfix) runs once for real. That second pass is
/// marked (<see cref="AllowOnePass"/>) and can never wait again, so there is no endless re-entry; if
/// the server still refuses, today's refusal follows from it.
/// </summary>
internal static class ArenaPostRaidSettleWait
{
    /// <summary>Added to the reported remaining time: the server's clock may be a moment ahead of the reply.</summary>
    internal const int MarginMs = 1000;

    /// <summary>
    /// The longest total wait ever accepted: the server's 30 s window plus slack. A reply that implies
    /// more (a changed window, a corrupt number) is refused as today instead of holding the loading screen.
    /// </summary>
    internal const int CapMs = 45000;

    /// <summary>How often a running wait looks at its abort conditions and refreshes the status text.</summary>
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    /// <summary>Seam for the checks; production always waits with <see cref="Task.Delay(TimeSpan)"/>.</summary>
    internal static Func<TimeSpan, Task> DelayAsync = Task.Delay;

    /// <summary>
    /// Shows a line on the loading screen (set by the plugin to EFT's matching status); null in the
    /// checks. Must never throw into the wait, see <see cref="Report"/>.
    /// </summary>
    internal static Action<string> StatusSink;

    private static int _epoch;
    private static object _onePass;

    /// <summary>The identity of the current raid negotiation; a waiter holding an older value must stop.</summary>
    internal static int CurrentEpoch => Volatile.Read(ref _epoch);

    internal static bool IsCurrent(int epoch) => CurrentEpoch == epoch;

    /// <summary>
    /// A new, unmarked <c>LocalRaidStarted</c> call began (any raid, Arena or ordinary): every wait
    /// still running belongs to an older negotiation and ends without starting anything.
    /// </summary>
    internal static int Supersede() => Interlocked.Increment(ref _epoch);

    /// <summary>
    /// Marks the next <c>LocalRaidStarted</c> call for exactly these settings as the waiter's own second
    /// pass. Consumed by the first Prefix that looks (<see cref="ConsumeOnePass"/>) and revoked by the
    /// caller right after the call returns, so no later or unrelated call can ever inherit it.
    /// </summary>
    internal static void AllowOnePass(object settings) => Volatile.Write(ref _onePass, settings);

    internal static void RevokeOnePass() => Interlocked.Exchange(ref _onePass, null);

    /// <summary>True only for the single marked second pass; every call consumes the mark, match or not.</summary>
    internal static bool ConsumeOnePass(object settings)
    {
        object marked = Interlocked.Exchange(ref _onePass, null);
        return marked != null && ReferenceEquals(marked, settings);
    }

    /// <summary>
    /// How long to hold this start back, or null for today's path unchanged. A wait needs a positive
    /// remaining time from the server, a total (remaining plus margin) inside <see cref="CapMs"/>, the
    /// first pass of this negotiation, and nothing of ours already armed or pending, so the outer
    /// Postfix has nothing to observe and no uncertain arm exists while the wait runs.
    /// </summary>
    internal static TimeSpan? Plan(int? remainingMs, bool secondPass, bool pendingArm, bool armedForNextRaid,
        bool ordinaryLifecycle)
    {
        if (secondPass || pendingArm || armedForNextRaid || ordinaryLifecycle)
            return null;
        if (remainingMs is not int remaining || remaining <= 0)
            return null;
        long total = (long)remaining + MarginMs;
        if (total > CapMs)
            return null;
        return TimeSpan.FromMilliseconds(total);
    }

    internal static string StatusText(TimeSpan remaining)
        => $"Arena: waiting for PitFireTeam to finish saving ({(int)Math.Ceiling(remaining.TotalSeconds)} s)...";

    /// <summary>
    /// Waits <paramref name="total"/> in <see cref="PollInterval"/> slices and returns true when the whole
    /// time passed, false the moment <paramref name="aborted"/> is true (checked before every slice and
    /// once more at the end). Never blocks a thread: each slice is an awaited delay.
    /// </summary>
    internal static async Task<bool> WaitAsync(TimeSpan total, Func<bool> aborted)
    {
        TimeSpan left = total;
        while (left > TimeSpan.Zero)
        {
            if (aborted())
                return false;
            Report(StatusText(left));
            TimeSpan slice = left < PollInterval ? left : PollInterval;
            await DelayAsync(slice);
            left -= slice;
        }

        return !aborted();
    }

    /// <summary>
    /// Waits, then runs the normal start once. <paramref name="start"/> is the patched
    /// <c>LocalRaidStarted</c> call; it runs only when the wait completed and nothing aborted it, with the
    /// one-pass mark set for exactly its synchronous part. An abort throws <paramref name="abortFailure"/>
    /// and starts nothing, so a cancelled wait can neither arm nor double-start.
    /// </summary>
    internal static async Task<T> WaitThenStartAsync<T>(TimeSpan total, Func<bool> aborted, object settings,
        Func<Task<T>> start, Func<Exception> abortFailure)
    {
        if (!await WaitAsync(total, aborted))
            throw abortFailure();

        Task<T> started;
        AllowOnePass(settings);
        try { started = start(); }
        finally { RevokeOnePass(); }
        return await started;
    }

    private static void Report(string text)
    {
        try { StatusSink?.Invoke(text); }
        catch { /* a status line is a courtesy; it must never fail or delay the start */ }
    }
}
