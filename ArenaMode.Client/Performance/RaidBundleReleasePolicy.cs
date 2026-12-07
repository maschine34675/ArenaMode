using System;
using System.Globalization;

namespace ArenaMode.Performance;

/// <summary>When Arena gives the bundle holds of finished Arena raids back (the setting's values).</summary>
public enum RaidBundleReleaseMode
{
    /// <summary>Keep them, so later matches load faster, and give the oldest match's back when memory runs low.</summary>
    WhenMemoryIsTight = 0,

    /// <summary>Give every match's back as soon as it is over: least memory, every match loads like the first.</summary>
    AfterEveryMatch = 1,

    /// <summary>The game's own behaviour: nothing is kept track of and nothing is given back.</summary>
    Off = 2,
}

/// <summary>
/// What is free at one moment. A negative value means "could not be read" or "is no limit". Free commit is what Windows
/// can still promise to programs (RAM plus page file, minus what is promised already): a game that runs out of it fails
/// although RAM is free; it is a limit only with a page file of fixed size (<see cref="RaidBundlePageFile"/>). Free
/// video memory is the card's memory minus what the loaded textures occupy.
/// </summary>
internal readonly struct RaidBundleMemory
{
    internal RaidBundleMemory(long freeRamBytes, long freeCommitBytes, long freeVideoBytes)
    {
        FreeRamBytes = freeRamBytes;
        FreeCommitBytes = freeCommitBytes;
        FreeVideoBytes = freeVideoBytes;
    }

    internal long FreeRamBytes { get; }
    internal long FreeCommitBytes { get; }
    internal long FreeVideoBytes { get; }

    internal static RaidBundleMemory Unknown => new(-1, -1, -1);

    internal bool AnyKnown => FreeRamBytes >= 0 || FreeCommitBytes >= 0 || FreeVideoBytes >= 0;

    /// <summary>The lowest of two readings, value by value; an unknown value never wins over a known one.</summary>
    internal static RaidBundleMemory Lowest(RaidBundleMemory a, RaidBundleMemory b)
        => new(Lower(a.FreeRamBytes, b.FreeRamBytes), Lower(a.FreeCommitBytes, b.FreeCommitBytes),
            Lower(a.FreeVideoBytes, b.FreeVideoBytes));

    private static long Lower(long a, long b) => a < 0 ? b : b < 0 ? a : Math.Min(a, b);
}

/// <summary>
/// What a raid took at its peak, above the level between raids. A negative value means "not measured": the policy then
/// assumes <see cref="RaidBundleReleasePolicy"/>'s defaults.
/// </summary>
internal readonly struct RaidBundleNeed
{
    internal RaidBundleNeed(long ramBytes, long commitBytes, long videoBytes)
    {
        RamBytes = ramBytes;
        CommitBytes = commitBytes;
        VideoBytes = videoBytes;
    }

    internal long RamBytes { get; }
    internal long CommitBytes { get; }
    internal long VideoBytes { get; }

    internal static RaidBundleNeed Unmeasured => new(-1, -1, -1);

    /// <summary>The larger of two needs, value by value; an unmeasured value never wins over a measured one.</summary>
    internal static RaidBundleNeed Largest(RaidBundleNeed a, RaidBundleNeed b)
        => new(Math.Max(a.RamBytes, b.RamBytes), Math.Max(a.CommitBytes, b.CommitBytes), Math.Max(a.VideoBytes, b.VideoBytes));
}

internal enum RaidBundleReleaseReason
{
    Keep = 0,
    AfterEveryMatch = 1,
    LowFreeRam = 2,
    LowFreeVideoMemory = 3,

    /// <summary>Nothing could be read: giving back is the choice that cannot run the machine out of memory.</summary>
    MemoryUnknown = 4,
    LowFreeCommit = 5,
}

/// <summary>
/// The one decision of the raid bundle release (docs/reviews/RAID-BUNDLE-RELEASE-20261130.md): may the holds of the oldest
/// finished raid be given back now. No Unity or EFT types. It is asked between raids only, and one "yes" releases one raid;
/// the caller asks again once that release has settled, so the newest raids, whose models the next match is most likely to
/// reuse, stay loaded longest.
///
/// A raid takes far more at its peak than it leaves behind (measured, Team DM 10v10 on Fort: about 5.5 GB of commit and
/// 3.6 GB of textures above the level between raids, against 1.5 GB that one kept raid costs). So the question is not
/// what is free now but what would be free at the peak of the next raid: free now minus what the last raids took. Holds are
/// given back while that would fall under what is wanted free.
/// </summary>
internal static class RaidBundleReleasePolicy
{
    internal const float MinFreeGB = 0.5f, MaxFreeGB = 32f, DefaultFreeRamGB = 2f, DefaultFreeVideoGB = 2f;

    /// <summary>Until a raid was measured: a Team DM 10v10 on Fort, measured on SPT-GPU-2 (2026-12-07: RAM 0.3 to 2.1 GB,
    /// commit 5.8 to 6.9 GB, textures 3.1 to 4.3 GB).</summary>
    internal const long DefaultRamNeedBytes = 2 * BytesPerGB, DefaultCommitNeedBytes = 6 * BytesPerGB, DefaultVideoNeedBytes = 4 * BytesPerGB;

    /// <summary>The page file must not run out; it need not have room to spare.</summary>
    internal const long CommitFloorBytes = BytesPerGB / 2;

    private const long BytesPerGB = 1024L * 1024L * 1024L;

    internal static RaidBundleReleaseReason Decide(RaidBundleReleaseMode mode, RaidBundleMemory free, RaidBundleNeed need,
        float freeRamGB, float freeVideoGB)
    {
        if (mode == RaidBundleReleaseMode.AfterEveryMatch) return RaidBundleReleaseReason.AfterEveryMatch;
        if (mode != RaidBundleReleaseMode.WhenMemoryIsTight) return RaidBundleReleaseReason.Keep; // Off, and any value from a newer file
        if (!free.AnyKnown) return RaidBundleReleaseReason.MemoryUnknown;
        if (free.FreeRamBytes >= 0 && AtPeak(free.FreeRamBytes, need.RamBytes, DefaultRamNeedBytes) < Floor(freeRamGB, DefaultFreeRamGB))
            return RaidBundleReleaseReason.LowFreeRam;
        if (free.FreeCommitBytes >= 0 && AtPeak(free.FreeCommitBytes, need.CommitBytes, DefaultCommitNeedBytes) < CommitFloorBytes)
            return RaidBundleReleaseReason.LowFreeCommit;
        if (free.FreeVideoBytes >= 0 && AtPeak(free.FreeVideoBytes, need.VideoBytes, DefaultVideoNeedBytes) < Floor(freeVideoGB, DefaultFreeVideoGB))
            return RaidBundleReleaseReason.LowFreeVideoMemory;
        return RaidBundleReleaseReason.Keep;
    }

    /// <summary>
    /// What a raid took: the level between raids before it minus the lowest level seen while it was prepared, ran and was
    /// torn down. Never negative; unmeasured where either reading is missing.
    /// </summary>
    internal static RaidBundleNeed Measure(RaidBundleMemory before, RaidBundleMemory lowest)
        => new(Taken(before.FreeRamBytes, lowest.FreeRamBytes), Taken(before.FreeCommitBytes, lowest.FreeCommitBytes),
            Taken(before.FreeVideoBytes, lowest.FreeVideoBytes));

    /// <summary>What is wanted free, in bytes; a value that is no number counts as the default.</summary>
    internal static long Floor(float freeGB, float defaultGB)
    {
        if (float.IsNaN(freeGB)) freeGB = defaultGB;
        return (long)(Math.Min(Math.Max(freeGB, MinFreeGB), MaxFreeGB) * BytesPerGB);
    }

    /// <summary>The reading, what a raid takes and what is wanted, as one log phrase.</summary>
    internal static string Describe(RaidBundleMemory free, RaidBundleNeed need, float freeRamGB, float freeVideoGB)
        => "RAM " + Part(free.FreeRamBytes, need.RamBytes, DefaultRamNeedBytes, Floor(freeRamGB, DefaultFreeRamGB))
           + "; commit " + Part(free.FreeCommitBytes, need.CommitBytes, DefaultCommitNeedBytes, CommitFloorBytes)
           + "; video memory " + Part(free.FreeVideoBytes, need.VideoBytes, DefaultVideoNeedBytes, Floor(freeVideoGB, DefaultFreeVideoGB));

    internal static string Describe(RaidBundleReleaseReason reason)
    {
        switch (reason)
        {
            case RaidBundleReleaseReason.AfterEveryMatch: return "after every match";
            case RaidBundleReleaseReason.LowFreeRam: return "the next raid would leave too little RAM free";
            case RaidBundleReleaseReason.LowFreeCommit: return "the next raid would run the page file out";
            case RaidBundleReleaseReason.LowFreeVideoMemory: return "the next raid would leave too little video memory free";
            case RaidBundleReleaseReason.MemoryUnknown: return "the memory could not be read";
            default: return "kept";
        }
    }

    private static long AtPeak(long free, long need, long defaultNeed) => free - (need >= 0 ? need : defaultNeed);

    private static long Taken(long before, long lowest) => before < 0 || lowest < 0 ? -1 : Math.Max(0, before - lowest);

    private static string Part(long free, long need, long defaultNeed, long floor)
        => free < 0
            ? "not a limit or unknown"
            : GB(free) + " GB free, a raid takes " + GB(need >= 0 ? need : defaultNeed) + (need >= 0 ? string.Empty : " (assumed)")
              + ", " + GB(floor) + " wanted at its peak";

    private static string GB(long bytes) => (bytes / (double)BytesPerGB).ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>
/// Whether free commit is a limit at all. Windows promises memory against RAM plus page file; a page file whose size
/// Windows manages grows when more is asked for, so what is free against its current size says nothing (measured on
/// SPT-GPU-2: a raid takes about 7 GB of commit for a moment, more than was free, and the page file simply grew in
/// earlier runs). Only a page file with a fixed upper size is a wall, and then what counts is what is free now plus what
/// the file may still grow by. No Windows types: the caller hands over the registry's page-file lines.
/// </summary>
internal static class RaidBundlePageFile
{
    private const long BytesPerMB = 1024L * 1024L;

    /// <summary>
    /// The commit that can still be had, or -1 when it is no limit. <paramref name="pagingFiles"/> are the lines of the
    /// registry value Session Manager\Memory Management\PagingFiles ("C:\pagefile.sys 16384 32768": path, initial and
    /// maximum size in MB; "?:\pagefile.sys", no sizes or two zeros mean Windows manages the size); null when they could
    /// not be read: then only what is free now is certain.
    /// </summary>
    internal static long FreeCommit(long freeCommitBytes, long currentPageFileBytes, string[] pagingFiles)
    {
        if (freeCommitBytes < 0) return -1;
        if (pagingFiles == null) return freeCommitBytes;
        long maximumBytes = 0;
        foreach (string line in pagingFiles)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!TryFixedMaximum(line, out long megabytes)) return -1; // managed by Windows: it grows as needed
            maximumBytes += megabytes * BytesPerMB;
        }

        return freeCommitBytes + Math.Max(0L, maximumBytes - Math.Max(0L, currentPageFileBytes));
    }

    // "path initial maximum" with both sizes above zero; everything else is a size Windows manages.
    private static bool TryFixedMaximum(string line, out long megabytes)
    {
        megabytes = 0;
        string text = line.Trim();
        if (text.StartsWith("?", StringComparison.Ordinal)) return false;
        string[] parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        if (!long.TryParse(parts[parts.Length - 2], NumberStyles.None, CultureInfo.InvariantCulture, out long initial)
            || !long.TryParse(parts[parts.Length - 1], NumberStyles.None, CultureInfo.InvariantCulture, out megabytes))
            return false;
        return initial > 0 && megabytes > 0;
    }
}
