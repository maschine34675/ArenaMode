using System;
using System.Globalization;

namespace ArenaMode.Performance;

/// <summary>
/// The decisions of team-assembly loading (2026-12-11; contract in
/// docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md, section D). Pure, so the tests can drive it; the
/// Unity-facing half is <see cref="TeamAssemblyLoad"/>.
///
/// What it decides: what may be written to the game's in-raid bundle limit
/// (<c>Diz.Resources.BundleLock.MaxConcurrentOperations</c>) while the teams of a Team Deathmatch or Domination
/// match assemble, and how one assembly reads in the log.
///
/// The game owns that number: unlimited outside a raid, 1 from just before the raid starts until the raid is left
/// (TarkovApplication.cs:813, 2896, 3017 and 3071 in the decompile). It never writes it during a raid. Three rules
/// keep this mod from ever owning it.
///
/// It is lifted only from the game's in-raid value. Any other number found there is somebody else's (the game
/// outside a raid, another mod) and is left alone.
///
/// A hold is only this policy's while the number still reads what this policy wrote. Once it reads anything else
/// the hold is forgotten without a write: the game's own reset when the raid is left must not be answered with a
/// stale 1.
///
/// Handing back writes the game's in-raid value, never a remembered one, and only over this policy's own number.
/// The setting's ceiling is far below the game's "unlimited", so the two can always be told apart.
/// </summary>
internal static class TeamAssemblyLoadPolicy
{
    /// <summary>What the game writes right before the raid starts.</summary>
    internal const int GameRaidLimit = 1;

    /// <summary>
    /// The setting's ceiling, never the game's int.MaxValue. 16 on the owner's decision of 2026-12-12 (256 before): above
    /// 8 the measured gain was small, and the one crash of the game in the measurements came in an assembly at 32.
    /// </summary>
    internal const int MaxLimit = 16;

    /// <summary>The step budget setting's ceiling, as a multiple of half the scheduler's frame budget.</summary>
    internal const float MaxStepBudget = 50f;

    internal struct State
    {
        /// <summary>This policy wrote <see cref="Written"/> and has neither handed it back nor lost it.</summary>
        internal bool Held;

        /// <summary>The number this policy last wrote; only meaningful while <see cref="Held"/>.</summary>
        internal int Written;
    }

    /// <summary>The limit a setting value asks for: 0 for "the game's own", else a limit above the game's.</summary>
    internal static int Wanted(bool assembling, int configured)
        => !assembling || configured <= GameRaidLimit ? 0 : configured > MaxLimit ? MaxLimit : configured;

    /// <summary>The scheduler step budget a setting value asks for while assembling: 0 for "the load boost's own".</summary>
    internal static float WantedStepBudget(bool assembling, float configured)
        => !assembling || float.IsNaN(configured) || configured <= 0f ? 0f : configured > MaxStepBudget ? MaxStepBudget : configured;

    /// <summary>
    /// One step. <paramref name="wanted"/> is 0 for "hand back" or a limit above the game's;
    /// <paramref name="current"/> is what the lock reads now. True with the number to write.
    /// </summary>
    internal static bool Step(ref State state, int wanted, int current, out int write)
    {
        write = 0;

        if (state.Held && current != state.Written)
        {
            // Overwritten since: the game left the raid, or something else chose a value.
            state.Held = false;
            state.Written = 0;
        }

        if (wanted > GameRaidLimit)
        {
            if (state.Held)
            {
                if (wanted == state.Written) return false;
            }
            else if (current != GameRaidLimit)
            {
                return false;
            }

            state.Held = true;
            state.Written = wanted;
            write = wanted;
            return true;
        }

        if (!state.Held) return false;

        state.Held = false;
        state.Written = 0;
        write = GameRaidLimit;
        return true;
    }

    /// <summary>
    /// What one assembly window looked like, sampled once a frame. Times are unscaled seconds. "Loading" is the bot
    /// creator's own counter (a bot's bundle-and-pool load is in flight); "in flight" is the lock's counter (bundles
    /// that hold a slot); "at the limit" means no further bundle could start in that frame. The limit is read
    /// after this service's own write of the frame, so a window lifted in its first frame reports the lifted
    /// value only (the write itself has its own Debug line). "Boost" is the load boost's hold on the scheduler's
    /// force mode: only under that hold does a step budget act at all.
    /// </summary>
    internal struct Window
    {
        internal int Frames;
        internal float Seconds, MaxFrameSeconds, LoadingSeconds, BundleSeconds, AtLimitSeconds;
        internal int PeakInFlight;

        /// <summary>The lowest and highest limit the lock read during the window; equal when it never changed.</summary>
        internal int LowestLimit, HighestLimit;

        /// <summary>Whether the lock could be read at all in at least one frame.</summary>
        internal bool LockSeen;

        /// <summary>Time under the load boost's hold, and the lowest and highest step budget it applied then.</summary>
        internal float BoostSeconds, LowestBudget, HighestBudget;

        /// <param name="appliedBudget">The step budget the load boost holds the scheduler at; 0 while it holds nothing.</param>
        internal void Sample(float frameSeconds, bool loading, bool lockRead, int inFlight, int limit, float appliedBudget)
        {
            if (float.IsNaN(frameSeconds) || frameSeconds < 0f) frameSeconds = 0f;
            Frames++;
            Seconds += frameSeconds;
            if (frameSeconds > MaxFrameSeconds) MaxFrameSeconds = frameSeconds;
            if (loading) LoadingSeconds += frameSeconds;
            if (appliedBudget > 0f)
            {
                if (HighestBudget <= 0f || appliedBudget < LowestBudget) LowestBudget = appliedBudget;
                if (appliedBudget > HighestBudget) HighestBudget = appliedBudget;
                BoostSeconds += frameSeconds;
            }
            if (!lockRead) return;
            if (!LockSeen)
            {
                LockSeen = true;
                LowestLimit = HighestLimit = limit;
            }
            else
            {
                if (limit < LowestLimit) LowestLimit = limit;
                if (limit > HighestLimit) HighestLimit = limit;
            }
            if (inFlight > PeakInFlight) PeakInFlight = inFlight;
            if (inFlight >= 1) BundleSeconds += frameSeconds;
            if (inFlight >= limit) AtLimitSeconds += frameSeconds;
        }
    }

    /// <summary>The one Debug line an assembly window leaves. <paramref name="why"/> names what closed it.</summary>
    internal static string Summary(Window w, string why, int configuredLimit, float configuredStepBudget, string asyncPriority, int inFlightAtEnd)
    {
        string Pct(float part) => w.Seconds > 0f
            ? (part / w.Seconds * 100f).ToString("F0", CultureInfo.InvariantCulture) + "%"
            : "0%";
        string limit = !w.LockSeen ? "not readable"
            : w.LowestLimit == w.HighestLimit ? Limit(w.HighestLimit)
            : Limit(w.LowestLimit) + " to " + Limit(w.HighestLimit);
        string boost = w.HighestBudget <= 0f ? "never held"
            : Pct(w.BoostSeconds) + " of the time at step budget "
              + (w.LowestBudget == w.HighestBudget ? Budget(w.HighestBudget) : Budget(w.LowestBudget) + " to " + Budget(w.HighestBudget));
        float meanMs = w.Frames > 0 ? w.Seconds / w.Frames * 1000f : 0f;
        return string.Format(CultureInfo.InvariantCulture,
            "Team assembly loading: window {0:F1}s ({1}), {2} frames, mean frame {3:F1} ms, max frame {4:F0} ms; "
            + "bundle limit {5} (setting {6}, step budget setting {7:0.##}, async priority {8}); "
            + "load boost {14}; "
            + "a bot load in flight {9} of the time, bundles loading {10}, at the limit {11}; "
            + "peak {12} bundles at once, {13} in flight at the end.",
            w.Seconds, why, w.Frames, meanMs, w.MaxFrameSeconds * 1000f,
            limit, configuredLimit, configuredStepBudget, asyncPriority,
            Pct(w.LoadingSeconds), Pct(w.BundleSeconds), Pct(w.AtLimitSeconds),
            w.PeakInFlight, inFlightAtEnd, boost);
    }

    private static string Budget(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Limit(int value) => value == int.MaxValue ? "unlimited" : value.ToString(CultureInfo.InvariantCulture);
}
