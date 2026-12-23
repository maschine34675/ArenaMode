namespace ArenaMode.Server.Rewards;

/// <summary>
/// The SPT server versions whose native startup, HTTP, update and save contracts were read for Arena's profile
/// protection and rewards. One list for all three gates: the startup payment (<see cref="ArenaRewardStartup"/>), the
/// request/update gates (<see cref="RewardReturnQuiescence"/>) and the server process identity
/// (<see cref="RewardReturnControl"/>). The request/update gates also guard the protected raid end, so on a version
/// that is not listed here no Arena raid can be armed and no session can be entered. Before adding a version, compare
/// its source with the last listed one as docs/reviews/SPT-417-NATIVE-REVIEW-20261223.md does.
/// </summary>
internal static class ReviewedNativeVersions
{
    private static readonly Version[] Reviewed = [new(4, 1, 6, 0), new(4, 1, 7, 0)];

    internal static IReadOnlyList<Version> All => Reviewed;

    internal static bool Contains(Version? version) => version is not null && Array.IndexOf(Reviewed, version) >= 0;
}
