using ArenaMode.Shared;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ArenaMode.Session;

/// <summary>What happens to a fatal event of a given time, see <see cref="RewardCaptureBuffer.TimeDeath"/>.</summary>
internal enum RewardDeathTiming { Keep, AtLimit, Drop }

/// <summary>Bounded plain-data journal. Never retains a Player or client profile.</summary>
internal sealed class RewardCaptureBuffer
{
    internal const int MaxRounds = 100, MaxLives = 20000;
    private long _sequence;
    private int _lives;
    private readonly Dictionary<long, RewardActorCapture> _actors = new Dictionary<long, RewardActorCapture>();
    private readonly Dictionary<long, RewardDeathCapture> _deaths = new Dictionary<long, RewardDeathCapture>();
    internal RewardCaptureRequest Packet { get; }
    internal RewardRoundCapture Current => Packet.Rounds.LastOrDefault();

    internal RewardCaptureBuffer(string run, string arm, string native)
        => Packet = new RewardCaptureRequest { RunId = run, ArmToken = arm, NativeEndIdentity = native };

    internal void BeginRound(int number)
    {
        if (Packet.Final || Current != null && Current.Number == number) return;
        if (number != Packet.Rounds.Count + 1 || Packet.Rounds.Count >= MaxRounds)
        { Invalidate(); return; }
        if (Current != null) Current.Closed = true;
        Packet.Rounds.Add(new RewardRoundCapture { Number = number });
        _actors.Clear(); _deaths.Clear();
    }

    internal void Advance(long milliseconds)
    {
        if (Packet.Final || Current == null || Current.Closed) return;
        if (milliseconds < Current.ObservedDurationMilliseconds || milliseconds > 86400000)
        { Invalidate(); return; }
        Current.ObservedDurationMilliseconds = milliseconds;
    }

    internal void Register(long body, string participant, string side, long milliseconds)
    {
        if (Packet.Final || Current == null || Current.Closed) return;
        if (_actors.TryGetValue(body, out var actor))
        {
            if (actor.ParticipantId != participant || actor.Side != side) Invalidate();
            return;
        }
        if (body <= 0 || string.IsNullOrWhiteSpace(participant) || ++_lives > MaxLives
            || milliseconds < 0 || milliseconds > Current.ObservedDurationMilliseconds)
        { Invalidate(); return; }
        actor = new RewardActorCapture { Body = body, ParticipantId = participant,
            Side = side, SpawnedAtMilliseconds = milliseconds };
        Current.Actors.Add(actor);
        _actors.Add(body, actor);
    }

    internal void Death(long victim, long? killer, string kind, long milliseconds)
    {
        if (Packet.Final || Current == null || Current.Closed) return;
        if (_deaths.TryGetValue(victim, out var existing))
        {
            // Give-up uses native damage first, then its exact confirmed-body
            // callback. One private final packet permits this explicit upgrade.
            if (kind == "LocalForfeit" && existing.Kind == "Environment" && killer == null)
                existing.Kind = kind;
            else if (existing.Kind != kind || existing.KillerBody != killer) Invalidate();
            return;
        }
        if (!_actors.ContainsKey(victim)
            || killer.HasValue && !_actors.ContainsKey(killer.Value)
            || milliseconds < 0 || milliseconds > Current.ObservedDurationMilliseconds
            || Current.Deaths.Count > 0 && milliseconds < Current.Deaths[Current.Deaths.Count - 1].AtMilliseconds)
        { Invalidate(); return; }
        var death = new RewardDeathCapture { Sequence = ++_sequence,
            AtMilliseconds = milliseconds, VictimBody = victim, KillerBody = killer, Kind = kind };
        Current.Deaths.Add(death);
        _deaths.Add(victim, death);
    }

    /// <summary>
    /// Which killer a fatal event is recorded with. A kill credited to a body that this round has not
    /// registered AND that is no longer alive in the world is a posthumous one: a tripwire or grenade of a
    /// life that ended before this round saw it (Labyrinth re-arms its tripwires for every Shadow of Tagilla
    /// life, and EFT credits a trap to its planter for as long as the trap exists). It is still a death, but
    /// it can be scored for nobody, so it is recorded like a death EFT names no killer for: without one. The
    /// game's own scoring of that kill is not this journal's business and stays as it is. A living body the
    /// round does not know is a capture defect, not a late credit, and Death keeps voiding it.
    /// </summary>
    internal long? CreditedKiller(long? killer, bool aliveInWorld)
        => killer.HasValue && !aliveInWorld && !_actors.ContainsKey(killer.Value) ? null : killer;

    /// <summary>
    /// The deadline of a recorded death, for every path that records one. The server accepts no death at or past
    /// the limit under a scoring rule and none past it under TeamElimination; a single one makes it reject the
    /// final report ("event-after-time-limit"), and the whole run is unpaid. What happens to a death from the limit
    /// on follows what the mode decided:
    /// <list type="bullet">
    /// <item>TeamScore, FreeForAllScore, LocalTarget, SoloElimination: from the limit on the mode settles the
    /// round by its clock before it counts anything else, so the death is dropped. Moving it below the limit
    /// would report a death the mode did not count, and the last opponent's would become an elimination
    /// win.</item>
    /// <item>TeamElimination: the mode counts the survivors when its timer expires, so a body that died while the
    /// round was still running (<paramref name="live"/>) is recorded at the limit, the last time the server
    /// accepts. Dropping it would report a dead body as a survivor, and a draw could be paid as a win. A death
    /// after the result was not counted by the mode and is dropped.</item>
    /// </list>
    /// Without a limit (0, as in every KillsOnly round) every death keeps its time.
    /// </summary>
    internal static RewardDeathTiming TimeDeath(string rule, long limitMilliseconds, long atMilliseconds, bool live)
    {
        if (limitMilliseconds <= 0 || atMilliseconds < limitMilliseconds) return RewardDeathTiming.Keep;
        return rule == "TeamElimination" && live ? RewardDeathTiming.AtLimit : RewardDeathTiming.Drop;
    }

    /// <summary>
    /// The side of a body under a fixed roster. Tactical names every body and its side when a round goes live, so a
    /// later fatal event takes the side from there instead of working it out a second time: a second answer made a
    /// PitFireTeam follower an opponent, and <see cref="Register"/> voids a run in which a known body changes its
    /// side. A body the roster does not name is an opponent.
    /// </summary>
    internal string FixedRosterSide(long body) => _actors.TryGetValue(body, out var actor) ? actor.Side : "Opponent";

    internal bool KnowsActor(long body) => _actors.ContainsKey(body);
    internal bool KnowsDeath(long body) => _deaths.ContainsKey(body);

    internal void CloseRound()
    { if (!Packet.Final && Current != null) Current.Closed = true; }

    internal void Invalidate()
    { if (!Packet.Final) Packet.State = "NoContest"; }

    internal RewardCaptureRequest Finish()
    {
        if (Packet.Final) return Packet;
        Packet.Final = true;
        Packet.Revision = 1;
        return Packet;
    }
}
