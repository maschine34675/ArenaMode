using ArenaMode.Server.Rewards;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// The one question every load step of the session economy asks before it does anything: does this server
/// process own a private Arena session, and for which profile? An interface so that tests can answer it.
/// Public, like the other contracts of the load steps: SPT's injection needs public constructors.
/// </summary>
public interface IArenaPrivateSessionGate
{
    /// <summary>
    /// The profile of the private Arena session this server process owns, or null when it owns none. Null
    /// means: change nothing. Never throws.
    /// </summary>
    MongoId? OwnedProfile();
}

/// <summary>
/// Answers from the ownership <see cref="ArenaRewardStartup"/> took at priority 0
/// (<see cref="RewardOfflineSession.StartPrivate"/>): the lease was read, the marker matched it, the normal
/// tree's server lock is held and the lease had not been activated before. Its lease names the one profile of
/// the private tree.
///
/// <see cref="ArenaServerInstance.IsArenaInstance"/> is deliberately not asked. It only says that
/// arena-session.json exists in the working directory, and a marker without an offline session starts an
/// ordinary server: left behind in a normal SPT folder, it would let the session economy change the real
/// traders and the real profile.
///
/// Singleton, so that one unreadable ownership is reported once although several steps ask.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class ArenaPrivateSessionGate(ISptLogger<ArenaPrivateSessionGate> logger) : IArenaPrivateSessionGate
{
    // Tests: the folder the ownership is asked for; null is the working directory, as in ArenaRewardStartup.
    internal Func<string>? Root { get; init; }
    private int _reported;

    /// <summary>
    /// The lease's profile, or null without an owned private session. A failure while asking also counts as
    /// null and is logged as one Warning for the process: unknown ownership never opens the gate.
    /// </summary>
    public MongoId? OwnedProfile()
    {
        try
        {
            var root = RewardStartupFiles.Canonical(Root?.Invoke() ?? Directory.GetCurrentDirectory());
            var owner = RewardOfflineSession.Owner(root);
            // Two returns, not a conditional expression: MongoId converts from string, so "cond ? null : id"
            // types as MongoId and hands out an empty id where null is meant.
            if (owner is null)
                return null;
            return new MongoId(owner.Lease.ProfileId);
        }
        catch (Exception exception)
        {
            if (Interlocked.Exchange(ref _reported, 1) == 0)
                logger.Warning("[ArenaMode] Session economy stays off for this start: the private session's ownership "
                    + $"could not be read ({exception.GetType().Name}: {exception.Message}).");
            return null;
        }
    }
}
