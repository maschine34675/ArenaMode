using System;
using System.Globalization;

namespace ArenaMode.Bots;

/// <summary>What one team-bot <c>BotCreationData.Create</c> measured. Seconds are real time.</summary>
internal struct TeamPreparationSample
{
    internal float CreateSeconds { get; set; }

    /// <summary>The LoadBots round trip; null when the hooks did not see the Create run through the profile client.</summary>
    internal float? BackendSeconds { get; set; }

    /// <summary>True when the profile came out of the client's pool: no backend call was made.</summary>
    internal bool PoolHit { get; set; }

    /// <summary>LoadBundlesAndCreatePools, from its call to the end of Create; null when it was never seen.</summary>
    internal float? BundleSeconds { get; set; }

    /// <summary>Prefab keys handed to LoadBundlesAndCreatePools; -1 when unknown.</summary>
    internal int PrefabKeys { get; set; }

    internal int Frames { get; set; }

    /// <summary>The longest frame inside the Create, in milliseconds; zero or negative when no sample was taken.</summary>
    internal float MaxFrameMs { get; set; }

    /// <summary>The load boost was held when the Create began or engaged while it ran.</summary>
    internal bool BoostActive { get; set; }
}

/// <summary>Per-faction sums of one assembly, for the one-line summary.</summary>
internal sealed class TeamPreparationFactionStats
{
    internal int Requests { get; private set; }
    internal int PoolHits { get; private set; }
    internal int Unattributed { get; private set; }
    internal double CreateSum { get; private set; }
    internal double CreateMax { get; private set; }
    internal double BackendSum { get; private set; }
    internal double BundleSum { get; private set; }

    internal void Add(in TeamPreparationSample sample)
    {
        Requests++;
        double create = Math.Max(0d, sample.CreateSeconds);
        CreateSum += create;
        CreateMax = Math.Max(CreateMax, create);
        if (sample.BackendSeconds is float backend) BackendSum += Math.Max(0f, backend);
        else if (!sample.PoolHit) Unattributed++;
        if (sample.PoolHit) PoolHits++;
        if (sample.BundleSeconds is float bundle) BundleSum += Math.Max(0f, bundle);
    }
}

/// <summary>
/// The text and the arithmetic of the team-preparation probe (docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md
/// is the contract; the hooks live in <c>TeamPreparationProbe</c>). Pure: no EFT or Unity types, so
/// ArenaMode.Tests links this file.
/// </summary>
internal static class TeamPreparationProbePolicy
{
    private static string S(float seconds) => seconds.ToString("F3", CultureInfo.InvariantCulture) + "s";
    private static string S(double seconds) => seconds.ToString("F3", CultureInfo.InvariantCulture) + "s";

    /// <summary>
    /// Mean frame time over the Create in milliseconds; null when no frame elapsed (the elapsed time of a
    /// Create that finished inside one frame says nothing about frame cost).
    /// </summary>
    internal static float? MeanFrameMs(float createSeconds, int frames)
        => frames > 0 && createSeconds >= 0f ? createSeconds * 1000f / frames : null;

    /// <summary>
    /// Time inside Create that is neither the backend round trip nor the bundle load: profile choice and the
    /// frames each continuation waited for. Never negative.
    /// </summary>
    internal static float OtherSeconds(in TeamPreparationSample sample)
        => Math.Max(0f, sample.CreateSeconds - (sample.BackendSeconds ?? 0f) - (sample.BundleSeconds ?? 0f));

    internal static string DescribeCreate(int requestId, string faction, in TeamPreparationSample sample)
    {
        string backend = sample.BackendSeconds is float b
            ? S(b) + " (LoadBots round trip)"
            : sample.PoolHit ? "0.000s (pool hit, no backend call)" : "n/a (Create did not pass the profile client)";
        string bundle = sample.BundleSeconds is float u
            ? S(u) + (sample.PrefabKeys >= 0 ? $" ({sample.PrefabKeys} prefab keys)" : "")
            : "n/a (no bundle load seen)";
        float? mean = MeanFrameMs(sample.CreateSeconds, sample.Frames);
        string frames = mean is float m
            ? $"frames={sample.Frames}, mean frame {m.ToString("F1", CultureInfo.InvariantCulture)} ms"
            : $"frames={sample.Frames}";
        if (sample.MaxFrameMs > 0f)
            frames += $", max frame {sample.MaxFrameMs.ToString("F1", CultureInfo.InvariantCulture)} ms";
        return $"Team Deathmatch preparation probe: request {requestId} ({faction}): create={S(sample.CreateSeconds)} = "
            + $"backend {backend} + bundles {bundle} + other {S(OtherSeconds(sample))}; {frames}; "
            + (sample.BoostActive ? "load boost active during it." : "load boost not active during it.");
    }

    internal static string DescribeSummary(string faction, TeamPreparationFactionStats stats)
    {
        if (stats == null || stats.Requests == 0)
            return $"Team Deathmatch assembly summary {faction}: no preparation requests.";
        string text = $"Team Deathmatch assembly summary {faction}: {stats.Requests} requests, "
            + $"create sum {S(stats.CreateSum)} max {S(stats.CreateMax)}, backend sum {S(stats.BackendSum)} "
            + $"({stats.PoolHits} pool hits), bundles sum {S(stats.BundleSum)}";
        return stats.Unattributed > 0 ? text + $", {stats.Unattributed} without hook attribution." : text + ".";
    }
}
